using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace BaseData.Domain.Boms;

/// <summary>
/// 物料清单表头（PRD F-B06），表 <c>basedata.bom</c>：BOM 编码、父项物料、版本号、生效日期、状态、备注，另有自定义字段。
/// 明细见 <see cref="BomLine"/>（表 <c>basedata.bom_line</c>）。状态只经状态机流转（<see cref="BomStatuses"/>）：
/// 草稿可改可删；审核中、已生效、已失效都不能直接修改，改动走「新建版本」（F-B06 规则 3）。
/// 同一父项物料同一时间至多一个已生效的 BOM（部分唯一索引兜底）。
/// </summary>
[Audited("basedata.bom", LabelProperty = "Code")]
public sealed class Bom : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int VersionNoMaxLength = 20;

    public const int RemarkMaxLength = 500;

    private readonly List<BomLine> _lines = [];

    private Bom()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>BOM 编码，租户内唯一，创建后不可修改；由编码规则生成或手工输入（F-K04）。</summary>
    public string Code { get; private set; } = "";

    /// <summary>父项物料，必须是自制件或委外件（由用例校验，物料属于另一聚合）。</summary>
    public Guid ParentMaterialId { get; private set; }

    /// <summary>版本号，同一父项下唯一（如 <c>V1</c>）。</summary>
    public string VersionNo { get; private set; } = "";

    public DateOnly? EffectiveDate { get; private set; }

    /// <summary>状态，见 <see cref="BomStatuses"/>。</summary>
    public string Status { get; private set; } = BomStatuses.Draft;

    public string? Remark { get; private set; }

    /// <summary>由哪个 BOM 新建版本而来（无则为首版）；仅作追溯，不做外键。</summary>
    public Guid? SourceBomId { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    /// <summary>明细行，按行号排序。</summary>
    public IReadOnlyList<BomLine> Lines => _lines;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（<c>xmin</c>）。任何行的变化都必须触碰表头（<see cref="Touch"/>），行不单独带版本（契约 §4.4）。</summary>
    public uint Version { get; private set; }

    /// <summary>新建草稿。</summary>
    public static Result<Bom> Create(
        string? code, Guid? parentMaterialId, string? versionNo, DateOnly? effectiveDate, string? remark, JsonObject ext,
        Guid? sourceBomId, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, BomFields.Code, code, CodeMaxLength);
        Validate(errors, parentMaterialId, versionNo, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Bom
        {
            Id = Guid.CreateVersion7(),
            Code = code!, // Check 已保证非空
            ParentMaterialId = parentMaterialId!.Value,
            VersionNo = versionNo!.Trim(),
            EffectiveDate = effectiveDate,
            Status = BomStatuses.Draft,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark,
            SourceBomId = sourceBomId,
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改表头（编码除外）。只有草稿可改，其余返回 <see cref="BomErrors.VersionLocked"/>。</summary>
    public Result Update(Guid? parentMaterialId, string? versionNo, DateOnly? effectiveDate, string? remark, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        if (Status != BomStatuses.Draft)
        {
            return new AppError(BomErrors.VersionLocked);
        }

        var errors = new List<FieldError>();
        Validate(errors, parentMaterialId, versionNo, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        ParentMaterialId = parentMaterialId!.Value; // Validate 已保证非空
        VersionNo = versionNo!.Trim();
        EffectiveDate = effectiveDate;
        Remark = string.IsNullOrWhiteSpace(remark) ? null : remark;
        Ext = ext;
        Touch(now, userId);
        return Result.Ok();
    }

    /// <summary>状态流转后写入新状态（流转是否合法由状态机判定，这里只校验取值）。</summary>
    public void SetStatus(string status, DateTimeOffset now, Guid userId)
    {
        if (!BomStatuses.All.Contains(status))
        {
            throw new ArgumentException($"未知的 BOM 状态：{status}", nameof(status));
        }

        Status = status;
        Touch(now, userId);
    }

    /// <summary>触碰表头：行变化时用它让 <c>xmin</c> 变化，使表头版本能代表整单（契约 §4.4）。</summary>
    public void Touch(DateTimeOffset now, Guid userId)
    {
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>加一行（行号由 <see cref="Renumber"/> 统一重排）。仅草稿。</summary>
    public void AddLine(BomLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        EnsureDraft();
        line.AttachTo(Id, TenantId);
        _lines.Add(line);
    }

    public void RemoveLine(BomLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        EnsureDraft();
        _lines.Remove(line);
    }

    /// <summary>按给定的行顺序重排行号（从 1 起，契约 §4.4：行号由服务端按数组顺序重排）。</summary>
    public void Renumber(IReadOnlyList<BomLine> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        for (var index = 0; index < ordered.Count; index++)
        {
            ordered[index].SetLineNo(index + 1);
        }

        _lines.Sort(static (left, right) => left.LineNo.CompareTo(right.LineNo));
    }

    private void EnsureDraft()
    {
        if (Status != BomStatuses.Draft)
        {
            throw new InvalidOperationException("只有草稿状态的 BOM 可以增删明细行。");
        }
    }

    private static void Validate(List<FieldError> errors, Guid? parentMaterialId, string? versionNo, string? remark)
    {
        if (parentMaterialId is null || parentMaterialId == Guid.Empty)
        {
            errors.Add(FieldError.Validation(BomFields.ParentMaterialId, "validation.required"));
        }

        Check(errors, BomFields.VersionNo, versionNo?.Trim(), VersionNoMaxLength);
        if (!string.IsNullOrWhiteSpace(remark) && remark.EnumerateRunes().Count() > RemarkMaxLength)
        {
            errors.Add(FieldError.Validation(BomFields.Remark, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = RemarkMaxLength }));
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
/// BOM 明细行（PRD F-B06），表 <c>basedata.bom_line</c>：行号、子项物料、用量、损耗率（%）、是否关键件、备注，另有行级自定义字段。
/// 「对应工序」（引用工艺路线中的工序）随工艺路线（BE-210）接入，目前没有该列。
/// </summary>
public sealed class BomLine : ITenantOwned, IExtensible
{
    public const int RemarkMaxLength = 200;

    /// <summary>用量上限（<c>numeric(18,6)</c> 的整数部分上限）。</summary>
    public const decimal QuantityMax = 999_999_999_999m;

    /// <summary>多级展开累计用量的封顶值（SQL 与应用层共用）：到达它就视为溢出。远小于 <see cref="decimal.MaxValue"/>，乘上限内的用量后仍可在 SQL 里算完。</summary>
    public const decimal CumulativeLimit = 1_000_000_000_000_000_000m;

    private BomLine()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid BomId { get; private set; }

    /// <summary>行号，从 1 起，由服务端按提交顺序重排。</summary>
    public int LineNo { get; private set; }

    public Guid ChildMaterialId { get; private set; }

    /// <summary>用量：按子项物料的计量单位精度舍入后保存（<c>numeric(18,6)</c>）。</summary>
    public decimal Qty { get; private set; }

    /// <summary>损耗率（%），0–100，两位小数。</summary>
    public decimal LossRate { get; private set; }

    public bool IsKeyPart { get; private set; }

    public string? Remark { get; private set; }

    public JsonObject Ext { get; private set; } = [];

    public static BomLine Create(Guid childMaterialId, decimal qty, decimal lossRate, bool isKeyPart, string? remark, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(ext);
        return new BomLine
        {
            Id = Guid.CreateVersion7(),
            ChildMaterialId = childMaterialId,
            Qty = qty,
            LossRate = lossRate,
            IsKeyPart = isKeyPart,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark,
            Ext = ext,
        };
    }

    public void Update(Guid childMaterialId, decimal qty, decimal lossRate, bool isKeyPart, string? remark, JsonObject ext)
    {
        ArgumentNullException.ThrowIfNull(ext);
        ChildMaterialId = childMaterialId;
        Qty = qty;
        LossRate = lossRate;
        IsKeyPart = isKeyPart;
        Remark = string.IsNullOrWhiteSpace(remark) ? null : remark;
        Ext = ext;
    }

    internal void SetLineNo(int lineNo) => LineNo = lineNo;

    internal void AttachTo(Guid bomId, Guid tenantId)
    {
        BomId = bomId;
        TenantId = tenantId;
    }
}

/// <summary>BOM 表头预置字段的键（契约 §3.2，camelCase）。</summary>
public static class BomFields
{
    public const string Code = "code";

    public const string ParentMaterialId = "parentMaterialId";

    public const string VersionNo = "versionNo";

    public const string EffectiveDate = "effectiveDate";

    public const string Status = "status";

    public const string Remark = "remark";

    /// <summary>明细子表在记录数据中的键。</summary>
    public const string Lines = "lines";
}

/// <summary>BOM 明细行预置字段的键。</summary>
public static class BomLineFields
{
    public const string LineNo = "lineNo";

    public const string ChildMaterialId = "childMaterialId";

    public const string Qty = "qty";

    public const string LossRate = "lossRate";

    public const string IsKeyPart = "isKeyPart";

    public const string Remark = "remark";
}

/// <summary>BOM 状态取值（显示名资源键 <c>state.basedata.bom.{值}</c>、列表筛选项 <c>enum.basedata.bom_status.{值}</c>）。</summary>
public static class BomStatuses
{
    public const string Draft = "draft";

    public const string InReview = "in_review";

    public const string Active = "active";

    public const string Inactive = "inactive";

    public static IReadOnlyList<string> All { get; } = [Draft, InReview, Active, Inactive];
}

/// <summary>BOM 状态机的动作（显示名资源键 <c>action.basedata.bom.{值}</c>）。</summary>
public static class BomActions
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
