using System.Text.Json.Nodes;
using BaseData.Domain.Processes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Routings;

/// <summary>
/// 工艺路线表头（PRD F-B05），表 <c>basedata.routing</c>：编码、名称、版本号、生效日期、状态、备注，另有自定义字段。
/// 「适用物料」（<see cref="RoutingMaterial"/>，没有行即通用路线）与「工序行」（<see cref="RoutingStep"/>）是两个子表。
/// 状态只经状态机流转（<see cref="RoutingStatuses"/>）：草稿可改可删；审核中、已生效、已失效都不能直接修改，改动走「新建版本」（F-B05 规则 1）。
/// 同一条路线的各个版本共用一个版本链（<see cref="LineageId"/>），版本号在链内唯一，链内至多一个已生效版本；
/// 同一物料同一时间只在一条生效路线里出现（F-B05 规则 2，部分唯一索引兜底，见 <see cref="RoutingMaterial.IsActive"/>）。
/// </summary>
[Audited("basedata.routing", LabelProperty = "Code")]
public sealed class Routing : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int NameMaxLength = 100;

    public const int VersionNoMaxLength = 20;

    public const int RemarkMaxLength = 500;

    private readonly List<RoutingMaterial> _materials = [];
    private readonly List<RoutingStep> _steps = [];

    private Routing()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>工艺路线编码，租户内唯一，创建后不可修改；由编码规则生成或手工输入（F-K04）。</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>版本号，同一版本链内唯一（如 <c>V1</c>）。</summary>
    public string VersionNo { get; private set; } = "";

    /// <summary>版本链：首版的 ID；新建版本沿用来源的版本链。</summary>
    public Guid LineageId { get; private set; }

    public DateOnly? EffectiveDate { get; private set; }

    /// <summary>状态，见 <see cref="RoutingStatuses"/>。</summary>
    public string Status { get; private set; } = RoutingStatuses.Draft;

    public string? Remark { get; private set; }

    /// <summary>由哪个版本新建而来（无则为首版）；仅作追溯，不做外键。</summary>
    public Guid? SourceRoutingId { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    /// <summary>适用物料；为空表示通用路线。</summary>
    public IReadOnlyList<RoutingMaterial> Materials => _materials;

    /// <summary>工序行，按顺序号排序。</summary>
    public IReadOnlyList<RoutingStep> Steps => _steps;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（<c>xmin</c>）。任何子表行的变化都必须触碰表头（<see cref="Touch"/>），行不单独带版本（契约 §4.4）。</summary>
    public uint Version { get; private set; }

    /// <summary>新建草稿。<paramref name="lineageId"/> 为空表示全新的路线（版本链取自己的 ID）。</summary>
    public static Result<Routing> Create(
        string? code, string? name, string? versionNo, DateOnly? effectiveDate, string? remark, JsonObject ext,
        Guid? sourceRoutingId, Guid? lineageId, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, RoutingFields.Code, code, CodeMaxLength);
        Validate(errors, name, versionNo, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var id = Guid.CreateVersion7();
        return new Routing
        {
            Id = id,
            Code = code!, // Check 已保证非空
            Name = name!.Trim(), // Validate 已保证非空
            VersionNo = versionNo!.Trim(),
            LineageId = lineageId ?? id,
            EffectiveDate = effectiveDate,
            Status = RoutingStatuses.Draft,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark,
            SourceRoutingId = sourceRoutingId,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改表头（编码除外）。只有草稿可改，其余返回 <see cref="RoutingErrors.VersionLocked"/>。</summary>
    public Result Update(string? name, string? versionNo, DateOnly? effectiveDate, string? remark, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        if (Status != RoutingStatuses.Draft)
        {
            return new AppError(RoutingErrors.VersionLocked);
        }

        var errors = new List<FieldError>();
        Validate(errors, name, versionNo, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Name = name!.Trim(); // Validate 已保证非空
        VersionNo = versionNo!.Trim();
        EffectiveDate = effectiveDate;
        Remark = string.IsNullOrWhiteSpace(remark) ? null : remark;
        Ext = ext;
        Touch(now, userId);
        return Result.Ok();
    }

    /// <summary>状态流转后写入新状态（流转是否合法由状态机判定，这里只校验取值）；同时同步适用物料的「生效」标记。</summary>
    public void SetStatus(string status, DateTimeOffset now, Guid userId)
    {
        if (!RoutingStatuses.All.Contains(status))
        {
            throw new ArgumentException($"未知的工艺路线状态：{status}", nameof(status));
        }

        Status = status;
        var active = status == RoutingStatuses.Active;
        foreach (var material in _materials)
        {
            material.SetActive(active);
        }

        Touch(now, userId);
    }

    /// <summary>触碰表头：子表行变化时用它让 <c>xmin</c> 变化，使表头版本能代表整单（契约 §4.4）。</summary>
    public void Touch(DateTimeOffset now, Guid userId)
    {
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    public void AddMaterial(RoutingMaterial row)
    {
        ArgumentNullException.ThrowIfNull(row);
        EnsureDraft();
        row.AttachTo(Id, TenantId);
        _materials.Add(row);
    }

    public void RemoveMaterial(RoutingMaterial row)
    {
        ArgumentNullException.ThrowIfNull(row);
        EnsureDraft();
        _materials.Remove(row);
    }

    /// <summary>加一道工序行（顺序号由 <see cref="RenumberSteps"/> 统一重排）。仅草稿。</summary>
    public void AddStep(RoutingStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        EnsureDraft();
        step.AttachTo(Id, TenantId);
        _steps.Add(step);
    }

    public void RemoveStep(RoutingStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        EnsureDraft();
        _steps.Remove(step);
    }

    /// <summary>按给定的行顺序重排顺序号（从 1 起，契约 §4.4：行号由服务端按数组顺序重排）。</summary>
    public void RenumberSteps(IReadOnlyList<RoutingStep> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        for (var index = 0; index < ordered.Count; index++)
        {
            ordered[index].SetSeqNo(index + 1);
        }

        _steps.Sort(static (left, right) => left.SeqNo.CompareTo(right.SeqNo));
    }

    private void EnsureDraft()
    {
        if (Status != RoutingStatuses.Draft)
        {
            throw new InvalidOperationException("只有草稿状态的工艺路线可以增删子表行。");
        }
    }

    private static void Validate(List<FieldError> errors, string? name, string? versionNo, string? remark)
    {
        Check(errors, RoutingFields.Name, name?.Trim(), NameMaxLength);
        Check(errors, RoutingFields.VersionNo, versionNo?.Trim(), VersionNoMaxLength);
        if (!string.IsNullOrWhiteSpace(remark) && remark.EnumerateRunes().Count() > RemarkMaxLength)
        {
            errors.Add(FieldError.Validation(RoutingFields.Remark, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = RemarkMaxLength }));
        }
    }

    private static void Check(List<FieldError> errors, string key, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(FieldError.Validation(key, "validation.required"));
        }
        else if (value.EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }
}

/// <summary>
/// 工艺路线的适用物料（子表 <c>materials</c>），表 <c>basedata.routing_material</c>：只有一个引用列。没有行表示通用路线。
/// <see cref="IsActive"/> 是所属路线「已生效」状态的冗余，由 <see cref="Routing.SetStatus"/> 同步，
/// 让「同一物料同一时间只有一条生效路线」可以用部分唯一索引 <c>(tenant_id, material_id) WHERE is_active</c> 兜底并发。
/// </summary>
public sealed class RoutingMaterial : ITenantOwned, IExtensible
{
    private RoutingMaterial()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid RoutingId { get; private set; }

    public Guid MaterialId { get; private set; }

    /// <summary>所属路线是否已生效（冗余，仅由 <see cref="Routing.SetStatus"/> 维护）。</summary>
    public bool IsActive { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    public static RoutingMaterial Create(Guid materialId, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(ext);
        return new RoutingMaterial { Id = Guid.CreateVersion7(), MaterialId = materialId, Ext = ext };
    }

    public void Update(Guid materialId, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(ext);
        MaterialId = materialId;
        Ext = ext;
    }

    internal void SetActive(bool active) => IsActive = active;

    internal void AttachTo(Guid routingId, Guid tenantId)
    {
        RoutingId = routingId;
        TenantId = tenantId;
    }
}

/// <summary>
/// 工艺路线的工序行（子表 <c>steps</c>，PRD F-B05），表 <c>basedata.routing_step</c>：顺序号、工序、准备工时、单件工时、标准批量、
/// 标准工时（公式计算，服务端维护）、加工类型（缺省带出工序的加工类型，可改）、备注，另有行级自定义字段。
/// </summary>
public sealed class RoutingStep : ITenantOwned, IExtensible
{
    public const int RemarkMaxLength = 200;

    /// <summary>工时与批量的上限（<c>numeric(18,6)</c> 的整数部分上限）。</summary>
    public const decimal HoursMax = 999_999_999_999m;

    /// <summary>标准工时保留的小数位数（契约样例 <c>routing.form.json</c>）。</summary>
    public const int HoursScale = 4;

    private RoutingStep()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid RoutingId { get; private set; }

    /// <summary>顺序号，从 1 起，由服务端按提交顺序重排。</summary>
    public int SeqNo { get; private set; }

    public Guid ProcessId { get; private set; }

    /// <summary>准备工时（小时）：一批只发生一次。</summary>
    public decimal SetupHours { get; private set; }

    /// <summary>单件工时（小时）。</summary>
    public decimal UnitHours { get; private set; }

    /// <summary>标准批量：准备工时按它摊到每件；按契约 §3.5 的固定精度取整为整数（向上取）。</summary>
    public decimal StandardBatch { get; private set; } = 1m;

    /// <summary>标准工时（小时），由公式计算（见 <see cref="RoutingFormulas"/>），只由服务端写入。</summary>
    public decimal StandardHours { get; private set; }

    /// <summary>加工类型，见 <see cref="ProcessingTypes"/>。</summary>
    public string ProcessingType { get; private set; } = ProcessingTypes.SelfMade;

    public string? Remark { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    public static RoutingStep Create(
        Guid processId, decimal setupHours, decimal unitHours, decimal standardBatch, decimal standardHours, string processingType, string? remark, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(processingType);
        ArgumentNullException.ThrowIfNull(ext);
        return new RoutingStep
        {
            Id = Guid.CreateVersion7(),
            ProcessId = processId,
            SetupHours = setupHours,
            UnitHours = unitHours,
            StandardBatch = standardBatch,
            StandardHours = standardHours,
            ProcessingType = processingType,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark,
            Ext = ext,
        };
    }

    public void Update(
        Guid processId, decimal setupHours, decimal unitHours, decimal standardBatch, decimal standardHours, string processingType, string? remark, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(processingType);
        ArgumentNullException.ThrowIfNull(ext);
        ProcessId = processId;
        SetupHours = setupHours;
        UnitHours = unitHours;
        StandardBatch = standardBatch;
        StandardHours = standardHours;
        ProcessingType = processingType;
        Remark = string.IsNullOrWhiteSpace(remark) ? null : remark;
        Ext = ext;
    }

    internal void SetSeqNo(int seqNo) => SeqNo = seqNo;

    internal void AttachTo(Guid routingId, Guid tenantId)
    {
        RoutingId = routingId;
        TenantId = tenantId;
    }
}

/// <summary>工艺路线表头预置字段的键（契约 §3.2，camelCase）。</summary>
public static class RoutingFields
{
    public const string Code = "code";

    public const string Name = "name";

    public const string VersionNo = "versionNo";

    public const string EffectiveDate = "effectiveDate";

    public const string Status = "status";

    public const string Remark = "remark";

    /// <summary>适用物料子表在记录数据中的键。</summary>
    public const string Materials = "materials";

    /// <summary>工序行子表在记录数据中的键。</summary>
    public const string Steps = "steps";
}

/// <summary>适用物料行的预置字段键。</summary>
public static class RoutingMaterialFields
{
    public const string MaterialId = "materialId";
}

/// <summary>工序行预置字段的键。</summary>
public static class RoutingStepFields
{
    public const string SeqNo = "seqNo";

    public const string ProcessId = "processId";

    public const string SetupHours = "setupHours";

    public const string UnitHours = "unitHours";

    public const string StandardBatch = "standardBatch";

    public const string StandardHours = "standardHours";

    public const string ProcessingType = "processingType";

    public const string Remark = "remark";
}

/// <summary>工艺路线状态取值（显示名资源键 <c>state.basedata.routing.{值}</c>、列表筛选项 <c>enum.basedata.routing_status.{值}</c>）。</summary>
public static class RoutingStatuses
{
    public const string Draft = "draft";

    public const string InReview = "in_review";

    public const string Active = "active";

    public const string Inactive = "inactive";

    public static IReadOnlyList<string> All { get; } = [Draft, InReview, Active, Inactive];
}

/// <summary>工艺路线状态机的动作（显示名资源键 <c>action.basedata.routing.{值}</c>）。</summary>
public static class RoutingActions
{
    /// <summary>提交审核：草稿 → 审核中。</summary>
    public const string Submit = "submit";

    /// <summary>审核通过 / 直接生效：审核中 → 已生效。</summary>
    public const string Approve = "approve";

    /// <summary>驳回：审核中 → 草稿（审批驳回时由回调触发）。</summary>
    public const string Reject = "reject";

    /// <summary>撤回：审核中 → 草稿（发起人撤回审批时由回调触发）。</summary>
    public const string Withdraw = "withdraw";

    /// <summary>失效：已生效 → 已失效。</summary>
    public const string Deactivate = "deactivate";
}

/// <summary>工艺路线用到的公式（F-K06，ADR 0060 / 0063）。公式只在服务端求值。</summary>
public static class RoutingFormulas
{
    /// <summary>
    /// 标准工时 = 准备工时按标准批量摊到每件 + 单件工时；标准批量不为正时不摊准备工时（保存时标准批量已校验为正，这里只是求值的兜底）。
    /// 引用的字段键与 <see cref="RoutingStepFields"/> 一致。
    /// </summary>
    public const string StandardHours = "IF([standardBatch] > 0, [setupHours] / [standardBatch], 0) + [unitHours]";
}
