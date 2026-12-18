using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Processes;
using BaseData.Domain.Processes;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;
using RecordValues = Platform.Kernel.Records.RecordValues;

namespace BaseData.Application.Processes;

/// <summary>
/// 工序用例（F-B04，BE-209）：表头 + 两个单列子表（报工权限 → 用户，不良品项 → 不良品项）的整单保存（契约 §4.4、ADR 0062）。
/// 读写、校验、编号、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，子表的读行 / 按 <c>id</c> 对比 / 输出由
/// 内核 <see cref="PickerRows{TRow}"/> 承担；本类只声明工序自己的差异：字段映射、两个子表的目标查询、被工艺路线引用后不可删。
/// 报工权限没有行表示「所有」用户可报工。
/// </summary>
public sealed class ProcessService(
    IProcessRepository repository,
    IProcessReferences usage,
    IBusinessObjectRegistry registry,
    RecordServiceDependencies dependencies)
    : RecordService<Process>(repository, dependencies)
{
    private static readonly PickerRows<ProcessReportUser> _reportUsers = new(
        ProcessFields.ReportUsers, ProcessRowFields.UserId, ProcessReportUserObject.Code, row => row.Id, row => row.UserId, row => row.Ext, (row, target, ext) => row.Change(target, ext));

    private static readonly PickerRows<ProcessDefectItem> _defectItems = new(
        ProcessFields.DefectItems, ProcessRowFields.DefectItemId, ProcessDefectItemObject.Code, row => row.Id, row => row.DefectItemId, row => row.Ext, (row, target, ext) => row.Change(target, ext));

    protected override string ObjectCode => ProcessObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(ProcessFields.Code),
        new(ProcessFields.Name),
        new(ProcessFields.ProcessingType),
        new(ProcessFields.Status),
    ];

    protected override RecordAccessors<Process> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksDetails => true;

    /// <summary>候选项：只含启用的工序，标签为「编号 名称」，<c>attrs.processingType</c> 带出加工类型（工艺路线行默认值）。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupAsync(keyword, currentPage, size, token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items =
                    [
                        .. items.Select(process => new LookupItem
                        {
                            Id = process.Id,
                            Label = $"{process.Code} {process.Name}",
                            Attrs = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["processingType"] = JsonSerializer.SerializeToElement(process.ProcessingType) },
                        }),
                    ],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 报工用户候选（引用字段 <c>lookupUrl</c>）：只含启用的用户，标签为姓名；不受用户数据范围限制，
    /// 因为选择报工用户的人（工艺员）通常没有查看用户列表的权限，且这里只暴露 ID 与姓名。
    /// </summary>
    public async Task<Result<LookupResponse>> LookupUsersAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupUsersAsync(keyword, currentPage, size, token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items = [.. items.Select(user => new LookupItem { Id = user.Id, Label = user.Name })],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    protected override Result<Process> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Process.Create(code, input.Text(ProcessFields.Name), input.Text(ProcessFields.ProcessingType), input.Text(ProcessFields.Status), ext, now, userId);

    protected override Result UpdateEntity(Process item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(ProcessFields.Name) ? input.Text(ProcessFields.Name) : item.Name,
            input.Has(ProcessFields.ProcessingType) ? input.Text(ProcessFields.ProcessingType) : item.ProcessingType,
            input.Has(ProcessFields.Status) ? input.Text(ProcessFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(Process item, RecordValueWriter writer)
    {
        writer.Add(ProcessFields.Code, item.Code);
        writer.Add(ProcessFields.Name, item.Name);
        writer.Add(ProcessFields.ProcessingType, item.ProcessingType);
        writer.Add(ProcessFields.Status, item.Status);
    }

    /// <summary>被工艺路线引用后不可删，只能停用。</summary>
    protected override async Task<Result> CheckDeletableAsync(Process item, CancellationToken cancellationToken) =>
        await usage.IsReferencedAsync(item.Id, cancellationToken).ConfigureAwait(false) ? CommonErrors.RecordReferenced : Result.Ok();

    /// <summary>校验用的表单 Schema 带上两个子表。</summary>
    protected override async Task<FormSchema> BuildSchemaAsync(ObjectFieldSet fields, FormMode mode, CancellationToken cancellationToken) =>
        await ObjectFormSchema.BuildAsync(ObjectCode, mode, registry, Dependencies.FieldProvider, Dependencies.FieldAccess, Dependencies.FormLayouts, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {ObjectCode} 未登记到元数据内核。");

    /// <summary>子表未提交视为未修改；提交了就按行 <c>id</c> 对比。</summary>
    protected override async Task<Result<object?>> ReadDetailsAsync(IReadOnlyDictionary<string, JsonElement> values, Process? existing, CancellationToken cancellationToken)
    {
        var users = await _reportUsers.ReadAsync(
            Dependencies, values, existing?.ReportUsers ?? [], await GetFieldsAsync(ProcessReportUserObject.Code, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        if (users.IsFailure)
        {
            return users.Error;
        }

        var defects = await _defectItems.ReadAsync(
            Dependencies, values, existing?.DefectItems ?? [], await GetFieldsAsync(ProcessDefectItemObject.Code, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        if (defects.IsFailure)
        {
            return defects.Error;
        }

        return Result.Ok<object?>(new ProcessDetails(users.Value, _reportUsers.IsSubmitted(values), defects.Value, _defectItems.IsSubmitted(values)));
    }

    /// <summary>目标须存在、不重复；新选用 / 改选的目标须启用（已有行的目标即使后来被停用也放行）。</summary>
    protected override async Task<Result> CheckDetailsAsync(object? details, Process? existing, CancellationToken cancellationToken)
    {
        var drafts = (ProcessDetails)details!;
        var userRefs = await repository.FindUsersAsync([.. drafts.Users.Select(draft => draft.TargetId).Distinct()], cancellationToken).ConfigureAwait(false);
        var users = _reportUsers.Validate(
            drafts.Users, _reportUsers.Current(existing?.ReportUsers ?? []), userRefs.ToDictionary(pair => pair.Key, pair => new PickerTarget(pair.Value.Name, pair.Value.Name, pair.Value.IsEnabled)));
        if (users.IsFailure)
        {
            return users;
        }

        var defectRefs = await repository.FindDefectItemsAsync([.. drafts.Defects.Select(draft => draft.TargetId).Distinct()], cancellationToken).ConfigureAwait(false);
        return _defectItems.Validate(
            drafts.Defects, _defectItems.Current(existing?.DefectItems ?? []), defectRefs.ToDictionary(pair => pair.Key, pair => new PickerTarget($"{pair.Value.Code} {pair.Value.Name}", pair.Value.Name, pair.Value.IsEnabled)));
    }

    protected override void ApplyDetails(Process item, object? details, bool isNew)
    {
        var drafts = (ProcessDetails)details!;
        if (isNew || drafts.UsersSubmitted)
        {
            _reportUsers.Apply(
                drafts.Users,
                [.. item.ReportUsers],
                (target, ext) => ProcessReportUser.Create(target, ext),
                row => { item.AddReportUser(row); repository.AddReportUser(row); },
                row => { item.RemoveReportUser(row); repository.RemoveReportUser(row); });
        }

        if (isNew || drafts.DefectsSubmitted)
        {
            _defectItems.Apply(
                drafts.Defects,
                [.. item.DefectItems],
                (target, ext) => ProcessDefectItem.Create(target, ext),
                row => { item.AddDefectItem(row); repository.AddDefectItem(row); },
                row => { item.RemoveDefectItem(row); repository.RemoveDefectItem(row); });
        }
    }

    protected override async Task<IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>?> PreviousDetailsAsync(Process item, CancellationToken cancellationToken) =>
        new Dictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>(StringComparer.Ordinal)
        {
            [ProcessFields.ReportUsers] = _reportUsers.Previous(item.ReportUsers, await GetFieldsAsync(ProcessReportUserObject.Code, cancellationToken).ConfigureAwait(false)),
            [ProcessFields.DefectItems] = _defectItems.Previous(item.DefectItems, await GetFieldsAsync(ProcessDefectItemObject.Code, cancellationToken).ConfigureAwait(false)),
        };

    protected override async Task WriteDetailsAsync(Process item, RecordDetailOutput output, CancellationToken cancellationToken)
    {
        var users = await repository.FindUsersAsync([.. item.ReportUsers.Select(row => row.UserId).Distinct()], cancellationToken).ConfigureAwait(false);
        var defects = await repository.FindDefectItemsAsync([.. item.DefectItems.Select(row => row.DefectItemId).Distinct()], cancellationToken).ConfigureAwait(false);
        await _reportUsers.WriteAsync(
            Dependencies,
            item.ReportUsers,
            await GetFieldsAsync(ProcessReportUserObject.Code, cancellationToken).ConfigureAwait(false),
            users.ToDictionary(pair => pair.Key, pair => new PickerTarget(pair.Value.Name, pair.Value.Name, pair.Value.IsEnabled)),
            output,
            cancellationToken).ConfigureAwait(false);
        await _defectItems.WriteAsync(
            Dependencies,
            item.DefectItems,
            await GetFieldsAsync(ProcessDefectItemObject.Code, cancellationToken).ConfigureAwait(false),
            defects.ToDictionary(pair => pair.Key, pair => new PickerTarget($"{pair.Value.Code} {pair.Value.Name}", pair.Value.Name, pair.Value.IsEnabled)),
            output,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>引用的用户 / 不良品项在校验之后被并发删除：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) =>
        exception is ProcessRelationViolatedException
            ? AppError.Validation(FieldError.Validation(ProcessFields.ReportUsers, "validation.reference_invalid"))
            : null;

    private sealed record ProcessDetails(IReadOnlyList<PickerRowDraft> Users, bool UsersSubmitted, IReadOnlyList<PickerRowDraft> Defects, bool DefectsSubmitted);
}
