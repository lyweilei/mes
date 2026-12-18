using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Equipments;
using BaseData.Domain.Equipments;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Records;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Equipments;

/// <summary>
/// 设备用例（F-B08，BE-305）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明设备自己的差异：字段映射、设备类型引用（须存在且启用，沿用原值不受停用影响）与显示名。
/// 本期设备只是档案，没有被其他业务引用，可直接删除。
/// </summary>
public sealed class EquipmentService(IEquipmentRepository repository, RecordServiceDependencies dependencies)
    : RecordService<Equipment>(repository, dependencies)
{
    protected override string ObjectCode => EquipmentObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(EquipmentFields.Code),
        new(EquipmentFields.Name),
        new(EquipmentFields.Model),
        new(EquipmentFields.TypeId, RecordInputKind.Reference),
        new(EquipmentFields.PurchaseDate),
        new(EquipmentFields.Supplier),
        new(EquipmentFields.Status),
    ];

    protected override RecordAccessors<Equipment> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksReferences => true;

    protected override Result<Equipment> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Equipment.Create(
            code,
            input.Text(EquipmentFields.Name),
            input.Text(EquipmentFields.Model),
            input.Reference(EquipmentFields.TypeId),
            input.Text(EquipmentFields.PurchaseDate),
            input.Text(EquipmentFields.Supplier),
            input.Text(EquipmentFields.Status),
            ext,
            now,
            userId);

    protected override Result UpdateEntity(Equipment item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(EquipmentFields.Name) ? input.Text(EquipmentFields.Name) : item.Name,
            input.Has(EquipmentFields.Model) ? input.Text(EquipmentFields.Model) : item.Model,
            TypeIdOf(input, item),
            input.Has(EquipmentFields.PurchaseDate) ? input.Text(EquipmentFields.PurchaseDate) : item.PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            input.Has(EquipmentFields.Supplier) ? input.Text(EquipmentFields.Supplier) : item.Supplier,
            input.Has(EquipmentFields.Status) ? input.Text(EquipmentFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(Equipment item, RecordValueWriter writer)
    {
        writer.Add(EquipmentFields.Code, item.Code);
        writer.Add(EquipmentFields.Name, item.Name);
        writer.Add(EquipmentFields.Model, item.Model);
        writer.Add(EquipmentFields.TypeId, item.TypeId);
        writer.Add(EquipmentFields.PurchaseDate, item.PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        writer.Add(EquipmentFields.Supplier, item.Supplier);
        writer.Add(EquipmentFields.Status, item.Status);
    }

    /// <summary>设备类型必须存在；新选的类型还须启用（停用的类型不可新选）。类型未变时不要求启用：已选的类型被停用后，设备仍可修改其他字段。</summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, Equipment? existing, CancellationToken cancellationToken)
    {
        var typeId = existing is null ? input.Reference(EquipmentFields.TypeId) : TypeIdOf(input, existing);
        if (typeId is not { } key)
        {
            return Result.Ok();
        }

        var type = await repository.FindTypeAsync(key, cancellationToken).ConfigureAwait(false);
        if (type is null)
        {
            return TypeInvalid();
        }

        var requireEnabled = existing is null || typeId != existing.TypeId;
        if (requireEnabled && !type.IsEnabled)
        {
            return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = type.Name });
        }

        return Result.Ok();
    }

    protected override async Task AddDisplayAsync(Equipment item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (item.TypeId is { } typeId
            && fields.Fields.Any(field => field.Key == EquipmentFields.TypeId)
            && await repository.FindTypeAsync(typeId, cancellationToken).ConfigureAwait(false) is { } type)
        {
            display[EquipmentFields.TypeId] = JsonSerializer.SerializeToElement($"{type.Code} {type.Name}");
        }
    }

    /// <summary>所选设备类型被并发删除：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) => exception is EquipmentTypeMissingException ? TypeInvalid() : null;

    private static Guid? TypeIdOf(RecordValues input, Equipment item) => input.Has(EquipmentFields.TypeId) ? input.Reference(EquipmentFields.TypeId) : item.TypeId;

    private static AppError TypeInvalid() => AppError.Validation(FieldError.Validation(EquipmentFields.TypeId, "validation.reference_invalid"));
}
