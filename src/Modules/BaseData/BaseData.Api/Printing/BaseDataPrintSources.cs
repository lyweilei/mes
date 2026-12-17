using System.Globalization;
using BaseData.Contracts.Materials;
using BaseData.Contracts.Routings;
using BaseData.Domain.Materials;
using BaseData.Domain.Routings;
using BaseData.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Metadata;
using Platform.Kernel.Printing;
using Platform.Kernel.Web;

namespace BaseData.Api.Printing;

/// <summary>
/// 物料打印数据源（FE-306）：所有值转成可直接印出的文本；引用印名称，选项印本地化名。
/// 在租户事务内读取，其他租户或不存在的 ID 不出现在结果里；字段权限隐藏的字段不印，可见的自定义字段按名称 / 选项名印出（<see cref="PrintValueFilter"/>）。
/// </summary>
public sealed class MaterialPrintDataSource(BaseDataDbContext db, LocaleResources locale, PrintValueFilter filter) : IPrintDataSource
{
    public string ObjectCode => MaterialObject.Code;

    public Task<IReadOnlyList<PrintRecord>> LoadAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<PrintRecord>>(
            async token =>
            {
                var visible = await filter.VisibleFieldsAsync(MaterialObject.Code, token).ConfigureAwait(false);
                var materials = await db.Materials.AsNoTracking().Where(material => ids.Contains(material.Id)).ToListAsync(token).ConfigureAwait(false);
                var categoryIds = materials.Where(material => material.CategoryId is not null).Select(material => material.CategoryId!.Value).Distinct().ToList();
                var uomIds = materials.Select(material => material.UomId).Distinct().ToList();
                var categories = await db.MaterialCategories.AsNoTracking().Where(category => categoryIds.Contains(category.Id))
                    .ToDictionaryAsync(category => category.Id, category => category.Name, token).ConfigureAwait(false);
                var units = await db.Units.AsNoTracking().Where(unit => uomIds.Contains(unit.Id))
                    .ToDictionaryAsync(unit => unit.Id, unit => unit.Name, token).ConfigureAwait(false);

                return [.. materials.Select(material => new PrintRecord(
                    material.Id,
                    filter.Build(
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        [MaterialFields.Code] = material.Code,
                        [MaterialFields.Name] = material.Name,
                        [MaterialFields.Spec] = material.Spec,
                        [MaterialFields.CategoryId] = material.CategoryId is { } categoryId ? categories.GetValueOrDefault(categoryId) : null,
                        [MaterialFields.MaterialType] = locale.Text($"enum.basedata.material_type.{material.MaterialType}"),
                        [MaterialFields.UomId] = units.GetValueOrDefault(material.UomId),
                        [MaterialFields.Status] = locale.Text($"enum.basedata.material_status.{material.Status}"),
                    },
                    material.Ext,
                    visible)))];
            },
            cancellationToken);
}

/// <summary>
/// 工艺路线打印数据源（FE-306）：表头 + 工序行（<c>steps</c>）。另给一个版面里可用 <c>{{materials}}</c> 引用的汇总值（适用物料，没有则印「通用」）。
/// 工时与批量按字段的小数位印出（数量舍入只在内核 / 领域层做，这里只格式化已舍入的值）。
/// </summary>
public sealed class RoutingPrintDataSource(BaseDataDbContext db, LocaleResources locale, PrintValueFilter filter) : IPrintDataSource
{
    public const string MaterialsKey = "materials";

    public string ObjectCode => RoutingObject.Code;

    public Task<IReadOnlyList<PrintRecord>> LoadAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<PrintRecord>>(
            async token =>
            {
                var visible = await filter.VisibleFieldsAsync(RoutingObject.Code, token).ConfigureAwait(false);
                var visibleSteps = await filter.VisibleFieldsAsync(RoutingStepObject.Code, token).ConfigureAwait(false);
                var routings = await db.Routings.AsNoTracking().Include(routing => routing.Steps).Include(routing => routing.Materials)
                    .Where(routing => ids.Contains(routing.Id)).AsSplitQuery().ToListAsync(token).ConfigureAwait(false);
                var processIds = routings.SelectMany(routing => routing.Steps).Select(step => step.ProcessId).Distinct().ToList();
                var materialIds = routings.SelectMany(routing => routing.Materials).Select(row => row.MaterialId).Distinct().ToList();
                var processes = await db.Processes.AsNoTracking().Where(process => processIds.Contains(process.Id))
                    .ToDictionaryAsync(process => process.Id, process => process.Name, token).ConfigureAwait(false);
                var materials = await db.Materials.AsNoTracking().Where(material => materialIds.Contains(material.Id))
                    .ToDictionaryAsync(material => material.Id, material => $"{material.Code} {material.Name}", token).ConfigureAwait(false);

                return [.. routings.Select(routing => ToRecord(routing, processes, materials, visible, visibleSteps))];
            },
            cancellationToken);

    private PrintRecord ToRecord(Routing routing, Dictionary<Guid, string> processes, Dictionary<Guid, string> materials, ObjectFieldSet visible, ObjectFieldSet visibleSteps)
    {
        var applicable = routing.Materials.Select(row => materials.GetValueOrDefault(row.MaterialId)).Where(text => text is not null).ToList();
        var values = filter.Build(
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [RoutingFields.Code] = routing.Code,
            [RoutingFields.Name] = routing.Name,
            [RoutingFields.VersionNo] = routing.VersionNo,
            [RoutingFields.EffectiveDate] = routing.EffectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            [RoutingFields.Status] = locale.Text($"enum.basedata.routing_status.{routing.Status}"),
            [RoutingFields.Remark] = routing.Remark,
            [MaterialsKey] = applicable.Count == 0 ? "通用" : string.Join("、", applicable),
        },
        routing.Ext,
        visible,
        MaterialsKey);

        var steps = routing.Steps.OrderBy(step => step.SeqNo).Select(step => (IReadOnlyDictionary<string, string?>)filter.Build(
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [RoutingStepFields.SeqNo] = step.SeqNo.ToString(CultureInfo.InvariantCulture),
            [RoutingStepFields.ProcessId] = processes.GetValueOrDefault(step.ProcessId),
            [RoutingStepFields.ProcessingType] = locale.Text($"enum.basedata.processing_type.{step.ProcessingType}"),
            [RoutingStepFields.SetupHours] = Format(step.SetupHours, 2),
            [RoutingStepFields.UnitHours] = Format(step.UnitHours, 4),
            [RoutingStepFields.StandardBatch] = Format(step.StandardBatch, 0),
            [RoutingStepFields.StandardHours] = Format(step.StandardHours, RoutingStep.HoursScale),
            [RoutingStepFields.Remark] = step.Remark,
        },
        step.Ext,
        visibleSteps)).ToList();

        return new PrintRecord(routing.Id, values)
        {
            Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal) { [RoutingFields.Steps] = steps },
        };
    }

    private static string Format(decimal value, int scale) => value.ToString("F" + scale, CultureInfo.InvariantCulture);
}
