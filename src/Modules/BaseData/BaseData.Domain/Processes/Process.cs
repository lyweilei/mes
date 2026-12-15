using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Processes;

/// <summary>
/// 工序（PRD F-B04），表 <c>basedata.process</c>：编号、名称、加工类型、启用 / 停用状态，另有自定义字段。
/// 「报工权限」（用户，没有行即所有用户）与「不良品项」是两个只含一个引用列的子表（契约暂不支持多选引用，ADR 0062 #2）。
/// 任何子表行的变化都要触碰表头（<see cref="Touch"/>），表头版本代表整单。
/// </summary>
[Audited("basedata.process", LabelProperty = "Code")]
public sealed class Process : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    private readonly List<ProcessReportUser> _reportUsers = [];
    private readonly List<ProcessDefectItem> _defectItems = [];

    private Process()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>工序编号，租户内唯一；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    /// <summary>工序名称，如「车削」，允许重复。</summary>
    public string Name { get; private set; } = "";

    /// <summary>加工类型，见 <see cref="ProcessingTypes"/>；作为工艺路线工序行「加工类型」的默认值。</summary>
    public string ProcessingType { get; private set; } = ProcessingTypes.SelfMade;

    /// <summary>状态，见 <see cref="ProcessStatuses"/>；停用后不能再被工艺路线选择。</summary>
    public string Status { get; private set; } = ProcessStatuses.Active;

    public bool IsEnabled => Status == ProcessStatuses.Active;

    public JsonObject Ext { get; private set; } = [];

    /// <summary>报工权限：被选中的用户；为空表示租户内所有启用用户都可报工（之后新增的用户自动包含）。</summary>
    public IReadOnlyList<ProcessReportUser> ReportUsers => _reportUsers;

    /// <summary>该工序可登记的不良品项；为空表示报工时只登记不良总数。</summary>
    public IReadOnlyList<ProcessDefectItem> DefectItems => _defectItems;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static Result<Process> Create(string? code, string? name, string? processingType, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, ProcessFields.Code, code, CodeMaxLength);
        Validate(errors, name, processingType, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Process
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Name = name!.Trim(), // Validate 已保证非空
            ProcessingType = processingType!, // 同上
            Status = string.IsNullOrWhiteSpace(status) ? ProcessStatuses.Active : status,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改除编号外的表头字段。</summary>
    public Result Update(string? name, string? processingType, string? status, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Validate(errors, name, processingType, status);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Validate 已保证非空
        ProcessingType = processingType!; // 同上
        Status = string.IsNullOrWhiteSpace(status) ? Status : status;
        Ext = ext;
        Touch(now, userId);
        return Result.Ok();
    }

    /// <summary>触碰表头：子表行变化时让 <c>xmin</c> 变化，使表头版本代表整单（契约 §4.4）。</summary>
    public void Touch(DateTimeOffset now, Guid userId)
    {
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    public void AddReportUser(ProcessReportUser row)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.AttachTo(Id, TenantId);
        _reportUsers.Add(row);
    }

    public void RemoveReportUser(ProcessReportUser row) => _reportUsers.Remove(row);

    public void AddDefectItem(ProcessDefectItem row)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.AttachTo(Id, TenantId);
        _defectItems.Add(row);
    }

    public void RemoveDefectItem(ProcessDefectItem row) => _defectItems.Remove(row);

    private static void Validate(List<FieldError> errors, string? name, string? processingType, string? status)
    {
        Check(errors, ProcessFields.Name, name, NameMaxLength);
        if (string.IsNullOrWhiteSpace(processingType))
        {
            errors.Add(FieldError.Validation(ProcessFields.ProcessingType, "validation.required"));
        }
        else if (!ProcessingTypes.All.Contains(processingType))
        {
            errors.Add(FieldError.Validation(ProcessFields.ProcessingType, "validation.option_invalid"));
        }

        if (!string.IsNullOrWhiteSpace(status) && !ProcessStatuses.All.Contains(status))
        {
            errors.Add(FieldError.Validation(ProcessFields.Status, "validation.option_invalid"));
        }
    }

    private static void Check(List<FieldError> errors, string key, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(FieldError.Validation(key, "validation.required"));
        }
        else if (value.Trim().EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }
}

/// <summary>工序子表行的共同形态：每行引用一个目标（用户或不良品项）并带自定义字段。</summary>
public interface IProcessRow
{
    Guid Id { get; }

    /// <summary>被引用记录的 ID。</summary>
    Guid TargetId { get; }

    JsonObject Ext { get; }

    void Change(Guid targetId, JsonObject ext);
}

/// <summary>报工权限行：该工序指定的一个报工用户。</summary>
public sealed class ProcessReportUser : ITenantOwned, IExtensible, IProcessRow
{
    private ProcessReportUser()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ProcessId { get; private set; }

    public Guid UserId { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    Guid IProcessRow.TargetId => UserId;

    public static ProcessReportUser Create(Guid userId, JsonObject ext) =>
        new() { Id = Guid.CreateVersion7(), UserId = userId, Ext = ext };

    public void Change(Guid targetId, JsonObject ext)
    {
        UserId = targetId;
        Ext = ext;
    }

    internal void AttachTo(Guid processId, Guid tenantId)
    {
        ProcessId = processId;
        TenantId = tenantId;
    }
}

/// <summary>不良品项行：该工序可登记的一个不良品项。</summary>
public sealed class ProcessDefectItem : ITenantOwned, IExtensible, IProcessRow
{
    private ProcessDefectItem()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ProcessId { get; private set; }

    public Guid DefectItemId { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    Guid IProcessRow.TargetId => DefectItemId;

    public static ProcessDefectItem Create(Guid defectItemId, JsonObject ext) =>
        new() { Id = Guid.CreateVersion7(), DefectItemId = defectItemId, Ext = ext };

    public void Change(Guid targetId, JsonObject ext)
    {
        DefectItemId = targetId;
        Ext = ext;
    }

    internal void AttachTo(Guid processId, Guid tenantId)
    {
        ProcessId = processId;
        TenantId = tenantId;
    }
}

/// <summary>工序预置字段的键（契约 §3.2，camelCase）。</summary>
public static class ProcessFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string ProcessingType = "processingType";

    public const string Status = "status";

    /// <summary>子表键：报工权限。</summary>
    public const string ReportUsers = "reportUsers";

    /// <summary>子表键：不良品项。</summary>
    public const string DefectItems = "defectItems";
}

/// <summary>子表行的预置列键。</summary>
public static class ProcessRowFields
{
    public const string UserId = "userId";

    public const string DefectItemId = "defectItemId";
}

/// <summary>加工类型取值（显示名资源键 <c>enum.basedata.processing_type.{值}</c>）：自制 / 委外。</summary>
public static class ProcessingTypes
{
    public const string SelfMade = "self_made";

    public const string Outsourced = "outsourced";

    public static IReadOnlyList<string> All { get; } = [SelfMade, Outsourced];
}

/// <summary>工序状态取值（显示名资源键 <c>enum.basedata.process_status.{值}</c>）：启用 / 停用。</summary>
public static class ProcessStatuses
{
    public const string Active = "active";

    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [Active, Disabled];
}
