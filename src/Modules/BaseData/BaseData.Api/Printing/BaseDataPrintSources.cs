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

    private static Dictionary<string, string?> Related(Material material, Dictionary<Guid, Named> units, Dictionary<Guid, Named> routings, ObjectFieldSet visible)
    {
        var related = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (units.GetValueOrDefault(material.UomId) is { } unit)
        {
            foreach (var (key, value) in PrintValueFilter.Related(MaterialFields.UomId, visible, unit.Code, unit.Name))
            {
                related[key] = value;
            }
        }

        if (material.DefaultRoutingId is { } routingId && routings.GetValueOrDefault(routingId) is { } routing)
        {
            foreach (var (key, value) in PrintValueFilter.Related(MaterialFields.DefaultRoutingId, visible, routing.Code, routing.Name))
            {
                related[key] = value;
            }
        }

        return related;
    }

    public Task<IReadOnlyList<PrintRecord>> LoadAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<PrintRecord>>(
            async token =>
            {
                var visible = await filter.VisibleFieldsAsync(MaterialObject.Code, token).ConfigureAwait(false);
                var materials = await db.Materials.AsNoTracking().Where(material => ids.Contains(material.Id)).ToListAsync(token).ConfigureAwait(false);
                var uomIds = materials.Select(material => material.UomId).Distinct().ToList();
                var units = await db.Units.AsNoTracking().Where(unit => uomIds.Contains(unit.Id))
                    .ToDictionaryAsync(unit => unit.Id, unit => new Named(unit.Code, unit.Name), token).ConfigureAwait(false);
                var routingIds = materials.Where(material => material.DefaultRoutingId is not null).Select(material => material.DefaultRoutingId!.Value).Distinct().ToList();
                var routings = await db.Routings.AsNoTracking().Where(routing => routingIds.Contains(routing.Id))
                    .ToDictionaryAsync(routing => routing.Id, routing => new Named(routing.Code, routing.Name), token).ConfigureAwait(false);

                return [.. materials.Select(material => new PrintRecord(
                    material.Id,
                    filter.Build(
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        [MaterialFields.Code] = material.Code,
                        [MaterialFields.Name] = material.Name,
                        [MaterialFields.Spec] = material.Spec,
                        [MaterialFields.MaterialType] = locale.Text($"enum.basedata.material_type.{material.MaterialType}"),
                        [MaterialFields.UomId] = units.GetValueOrDefault(material.UomId)?.Name,
                        [MaterialFields.Status] = locale.Text($"enum.basedata.material_status.{material.Status}"),
                    },
                    material.Ext,
                    visible))
                {
                    Related = Related(material, units, routings, visible),
                    Attachments = PrintValueFilter.Attachments(material.Ext, visible),
                })];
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
                    .ToDictionaryAsync(process => process.Id, process => new Named(process.Code, process.Name), token).ConfigureAwait(false);
                var materials = await db.Materials.AsNoTracking().Where(material => materialIds.Contains(material.Id))
                    .ToDictionaryAsync(material => material.Id, material => $"{material.Code} {material.Name}", token).ConfigureAwait(false);

                return [.. routings.Select(routing => ToRecord(routing, processes, materials, visible, visibleSteps))];
            },
            cancellationToken);

    private PrintRecord ToRecord(Routing routing, Dictionary<Guid, Named> processes, Dictionary<Guid, string> materials, ObjectFieldSet visible, ObjectFieldSet visibleSteps)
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

        var steps = routing.Steps.OrderBy(step => step.SeqNo).Select(step =>
        {
            var row = filter.Build(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [RoutingStepFields.SeqNo] = step.SeqNo.ToString(CultureInfo.InvariantCulture),
                [RoutingStepFields.ProcessId] = processes.GetValueOrDefault(step.ProcessId)?.Name,
                [RoutingStepFields.ProcessingType] = locale.Text($"enum.basedata.processing_type.{step.ProcessingType}"),
                [RoutingStepFields.SetupHours] = Format(step.SetupHours, 2),
                [RoutingStepFields.UnitHours] = Format(step.UnitHours, 4),
                [RoutingStepFields.StandardBatch] = Format(step.StandardBatch, 0),
                [RoutingStepFields.StandardHours] = Format(step.StandardHours, RoutingStep.HoursScale),
                [RoutingStepFields.Remark] = step.Remark,
            },
            step.Ext,
            visibleSteps);

            // 字段选择器提供的「工序.编码 / 工序.名称」展开路径，行数据里要有对应的值（引用字段不可见时不给）
            if (processes.GetValueOrDefault(step.ProcessId) is { } process)
            {
                foreach (var (key, value) in PrintValueFilter.Related(RoutingStepFields.ProcessId, visibleSteps, process.Code, process.Name))
                {
                    row[key] = value;
                }
            }

            return (IReadOnlyDictionary<string, string?>)row;
        }).ToList();

        var orderedSteps = routing.Steps.OrderBy(step => step.SeqNo).ToList();
        var stepFiles = orderedSteps.Select(step => (IReadOnlyDictionary<string, IReadOnlyList<Guid>>)PrintValueFilter.Attachments(step.Ext, visibleSteps)).ToList();

        return new PrintRecord(routing.Id, values)
        {
            Details = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>(StringComparer.Ordinal) { [RoutingFields.Steps] = steps },
            Attachments = PrintValueFilter.Attachments(routing.Ext, visible),
            DetailAttachments = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<Guid>>>>(StringComparer.Ordinal) { [RoutingFields.Steps] = stepFiles },
        };
    }

    private static string Format(decimal value, int scale) => value.ToString("F" + scale, CultureInfo.InvariantCulture);
}
internal sealed record Named(string Code, string Name);
