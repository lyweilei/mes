using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;

namespace Sample.Domain.Vouchers;

/// <summary>
/// 样例单据（BE-408），表 <c>sample.voucher</c>：编号、标题、备注、状态，另有自定义字段（<see cref="Ext"/>）与附件。
/// 状态只经状态机流转（草稿 → 已提交 → 已完成 / 已取消），不能通过修改接口直接改。
/// </summary>
[Audited("sample.voucher", LabelProperty = "Code")]
public sealed class Voucher : ITenantOwned, IExtensible, IVersioned
{
    public const int CodeMaxLength = 50;

    public const int TitleMaxLength = 100;

    public const int RemarkMaxLength = 500;

    private Voucher()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>单据编号，租户内唯一；创建后不可修改。</summary>
    public string Code { get; private set; } = "";

    public string Title { get; private set; } = "";

    /// <summary>备注，可空。</summary>
    public string? Remark { get; private set; }

    /// <summary>状态，见 <see cref="VoucherStatuses"/>；只由 <see cref="SetStatus"/> 改。</summary>
    public string Status { get; private set; } = VoucherStatuses.Draft;

    /// <summary>自定义字段值，只经由内核的 <c>ExtensionValues</c> 读写。</summary>
    public JsonObject Ext { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    /// <summary>乐观并发版本（PostgreSQL <c>xmin</c>，docs/standards/06 §5）。</summary>
    public uint Version { get; private set; }

    /// <summary>只有草稿可以编辑、删除。</summary>
    public bool IsEditable => Status == VoucherStatuses.Draft;

    public static Result<Voucher> Create(string? code, string? title, string? remark, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Check(errors, VoucherFields.Code, code, CodeMaxLength, required: true);
        Validate(errors, title, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new Voucher
        {
            Id = Guid.CreateVersion7(),
            Code = code!.Trim(), // Check 已保证非空
            Title = title!.Trim(), // Validate 已保证非空
            Remark = Normalize(remark),
            Ext = ext,
            CreatedAt = now,
            CreatedBy = userId,
            UpdatedAt = now,
            UpdatedBy = userId,
        };
    }

    /// <summary>修改除编号与状态外的字段。</summary>
    public Result Update(string? title, string? remark, JsonObject ext, DateTimeOffset now, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(ext);

        var errors = new List<FieldError>();
        Validate(errors, title, remark);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        Title = title!.Trim(); // Validate 已保证非空
        Remark = Normalize(remark);
        Ext = ext;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Ok();
    }

    /// <summary>状态机流转后写入新状态（流转是否合法由内核状态机判定）。</summary>
    public void SetStatus(string status, DateTimeOffset now, Guid userId)
    {
        if (!VoucherStatuses.All.Contains(status))
        {
            throw new ArgumentException($"未知的样例单据状态：{status}", nameof(status));
        }

        Status = status;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    private static void Validate(List<FieldError> errors, string? title, string? remark)
    {
        Check(errors, VoucherFields.Title, title, TitleMaxLength, required: true);
        Check(errors, VoucherFields.Remark, remark, RemarkMaxLength, required: false);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>必填与最多字数，判定方法同契约 §4.3：只含空白视为未填；字数按 Unicode 码点计。</summary>
    private static void Check(List<FieldError> errors, string key, string? value, int maxLength, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add(FieldError.Validation(key, "validation.required"));
            }
        }
        else if (value.Trim().EnumerateRunes().Count() > maxLength)
        {
            errors.Add(FieldError.Validation(key, "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = maxLength }));
        }
    }
}

/// <summary>样例单据预置字段的键（契约 §3.2，camelCase，同时是值路径）。</summary>
public static class VoucherFields
{
    public const string Code = "code";

    public const string Title = "title";

    public const string Remark = "remark";

    public const string Status = "status";
}

/// <summary>样例单据状态（显示名资源键 <c>state.sample.voucher.{值}</c>，下拉选项 <c>enum.sample.voucher_status.{值}</c>）。</summary>
public static class VoucherStatuses
{
    public const string Draft = "draft";

    public const string Submitted = "submitted";

    public const string Completed = "completed";

    public const string Cancelled = "cancelled";

    public static IReadOnlyList<string> All { get; } = [Draft, Submitted, Completed, Cancelled];
}

/// <summary>样例单据状态机的动作（显示名资源键 <c>action.sample.voucher.{值}</c>）。</summary>
public static class VoucherActions
{
    /// <summary>提交：草稿 → 已提交。</summary>
    public const string Submit = "submit";

    /// <summary>完成：已提交 → 已完成。</summary>
    public const string Complete = "complete";

    /// <summary>取消：草稿 / 已提交 → 已取消。</summary>
    public const string Cancel = "cancel";
}
