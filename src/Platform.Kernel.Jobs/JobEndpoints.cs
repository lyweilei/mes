using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Web;

namespace Platform.Kernel.Jobs;

/// <summary>任务中心接口（F-K09），挂在 <c>/api/kernel/jobs</c> 下。只要求登录：每个用户只能看到和操作自己提交的任务，别人的任务 ID 按不存在处理。</summary>
internal static class JobEndpoints
{
    public static void MapJobs(this IEndpointRouteBuilder kernel)
    {
        var jobs = kernel.MapGroup("/jobs").RequireAuthorization();

        jobs.MapGet("/", async (string? status, int? limit, Guid? beforeId, JobTaskService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(status, limit, beforeId, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListJobs")
            .WithSummary("我的任务（新的在前；status 可筛选；beforeId 为上一页最后一条的 ID）")
            .Produces<List<JobTaskDto>>();

        jobs.MapGet("/{id:guid}", async (Guid id, JobTaskService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetJob")
            .WithSummary("任务详情与进度")
            .Produces<JobTaskDto>();

        jobs.MapPost("/{id:guid}/cancel", async (Guid id, JobTaskService service, CancellationToken cancellationToken) =>
                (await service.CancelAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("CancelJob")
            .WithSummary("取消任务（待执行的立即取消，执行中的在下一次进度上报时停止）")
            .Produces<JobTaskDto>();

        jobs.MapGet("/{id:guid}/download", async (Guid id, JobTaskService service, CancellationToken cancellationToken) =>
                (await service.GetDownloadAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetJobDownload")
            .WithSummary("结果文件的短时效下载地址")
            .Produces<JobDownloadDto>();

        jobs.MapDelete("/{id:guid}", async (Guid id, JobTaskService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("DeleteJob")
            .WithSummary("删除已结束的任务及其结果文件");
    }
}
