using System.Text.Json.Nodes;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;
using Platform.Kernel.Records;
using Platform.Kernel.Workflow;
using Sample.Contracts.Vouchers;
using Sample.Domain.Vouchers;

namespace Sample.Application.Vouchers;

/// <summary>
/// 样例单据用例（BE-408）：读写、校验、编码、并发、列表查询、导出等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明单据自己的差异：字段映射、只有草稿可改可删、状态流转（内核状态机）。
/// </summary>
public sealed class VoucherService(IVoucherRepository repository, IStateMachineService stateMachine, RecordServiceDependencies dependencies)
    : RecordService<Voucher>(repository, dependencies)
{
    protected override string ObjectCode => VoucherObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
        [new(VoucherFields.Code), new(VoucherFields.Title), new(VoucherFields.Remark)];

    protected override RecordAccessors<Voucher> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override Result<Voucher> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Voucher.Create(code, input.Text(VoucherFields.Title), input.Text(VoucherFields.Remark), ext, now, userId);

    protected override Result UpdateEntity(Voucher item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(VoucherFields.Title) ? input.Text(VoucherFields.Title) : item.Title,
            input.Has(VoucherFields.Remark) ? input.Text(VoucherFields.Remark) : item.Remark,
            ext,
            now,
            userId);

    protected override void WriteValues(Voucher item, RecordValueWriter writer)
    {
        writer.Add(VoucherFields.Code, item.Code);
        writer.Add(VoucherFields.Title, item.Title);
        writer.Add(VoucherFields.Remark, item.Remark);
        writer.Add(VoucherFields.Status, item.Status);
    }

    /// <summary>只有草稿可修改；状态不接受提交（预置字段只读，由表单校验拦下），只经流转动作变更。</summary>
    protected override Task<Result> CheckEditableAsync(Voucher item, CancellationToken cancellationToken) => Task.FromResult(EditableOrError(item));

    /// <summary>只有草稿可删（物理删除）；不再需要的非草稿单据请取消。</summary>
    protected override Task<Result> CheckDeletableAsync(Voucher item, CancellationToken cancellationToken) => Task.FromResult(EditableOrError(item));

    /// <summary>当前用户在该单据当前状态下可执行的动作（详情页按钮据此显示）。</summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var status = await repository.ExecuteInTransactionAsync(async token => (await repository.FindAsync(id, token).ConfigureAwait(false))?.Status, cancellationToken).ConfigureAwait(false);
        return status is null ? AppError.NotFound() : await stateMachine.GetAvailableActionsAsync(VoucherObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 状态流转（提交 / 完成 / 取消）：状态与权限由内核状态机判定，成功后写入新状态；变更前后值由 <c>[Audited]</c> 记入操作日志。
    /// 需要带回 <paramref name="version"/>，同一单据被并发流转时后到者得到并发冲突。
    /// </summary>
    public async Task<Result<RecordData>> FireAsync(Guid id, string action, long version, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } item)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsync(VoucherObject.Code, item.Id, item.Status, action, item, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    item.SetStatus(fired.Value.To, Dependencies.Time.GetUtcNow(), Dependencies.TenantContext.UserId!.Value); // RequireUser 已确认
                    repository.ExpectVersion(item, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    private static Result EditableOrError(Voucher item) => item.IsEditable ? Result.Ok() : new AppError(VoucherErrors.NotEditable);
}
