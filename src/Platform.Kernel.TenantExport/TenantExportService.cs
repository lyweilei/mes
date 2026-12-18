using BuildingBlocks.Errors;
using Platform.Kernel.Accounts;
using Platform.Kernel.Auditing;
using Platform.Kernel.Errors;
using Platform.Kernel.Jobs;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.TenantExport;

/// <summary>验证码已发出（前端据此倒计时）。</summary>
public sealed record TenantExportCodeDto(int ResendAfterSeconds, int ExpiresInSeconds);

/// <summary>申请全量导出。</summary>
public sealed record TenantExportRequest
{
    /// <summary>发到申请人自己手机号上的二次验证码。</summary>
    public string? Code { get; init; }
}

/// <summary>全量导出任务已提交：进度与结果文件在任务中心（<c>/api/kernel/jobs/{taskId}</c>）。</summary>
public sealed record TenantExportJobDto(Guid TaskId);

/// <summary>
/// 租户数据导出申请（BE-407，ADR 0090）：先向申请人自己的手机号发验证码，再带验证码申请；验证通过才提交后台任务，
/// 申请与完成都记操作日志。接口权限由路由上的 <c>kernel.tenant_export.manage</c> 控制（预置租户管理员拥有）。
/// </summary>
internal sealed class TenantExportService(
    ITenantContext tenantContext,
    IAccountReverifier reverifier,
    IJobCenter jobs,
    IAuditLog audit)
{
    /// <summary>操作日志里的对象代码。</summary>
    public const string ObjectCode = "kernel.tenant_export";

    public async Task<Result<TenantExportCodeDto>> SendCodeAsync(string? clientIp, string? deviceId, CancellationToken cancellationToken)
    {
        if (tenantContext is not { TenantId: { } tenantId, UserId: { } userId })
        {
            return AuthErrors.SessionExpired;
        }

        var sent = await reverifier.SendCodeAsync(tenantId, userId, clientIp, deviceId, cancellationToken).ConfigureAwait(false);
        return sent.IsSuccess ? new TenantExportCodeDto(sent.Value.ResendAfterSeconds, sent.Value.ExpiresInSeconds) : sent.Error;
    }

    public async Task<Result<TenantExportJobDto>> RequestAsync(TenantExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenantContext is not { TenantId: { } tenantId, UserId: { } userId })
        {
            return AuthErrors.SessionExpired;
        }

        if (string.IsNullOrWhiteSpace(request.Code))
        {
            return AppError.Validation(FieldError.Validation("code", "validation.required"));
        }

        var verified = await reverifier.VerifyAsync(tenantId, userId, request.Code, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        var taskId = await jobs.EnqueueAsync(
            new JobRequest
            {
                Type = TenantExportJobHandler.JobType,
                TitleKey = "ui.kernel.tenant_export.job.title",
                ObjectCode = ObjectCode,
            },
            cancellationToken).ConfigureAwait(false);

        await audit.WriteAsync(
            new AuditEntry
            {
                Category = AuditCategories.ImportExport,
                Action = AuditActions.Export,
                ObjectCode = ObjectCode,
                Detail = $"phase=requested; task={taskId}",
            },
            cancellationToken).ConfigureAwait(false);
        return new TenantExportJobDto(taskId);
    }
}
