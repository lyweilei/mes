using System.Net;
using System.Text.Json;
using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests.Specs.Kernel;

/// <summary>任务中心接口（BE-301）的跨租户用例：任务、进度、结果文件只属于所在租户的提交人。</summary>
public sealed class JobIsolationSpec : TenantIsolationSpec
{
    private const string Jobs = "/api/kernel/jobs";

    public override IEnumerable<CrossTenantCase> Cases =>
    [
        CrossTenantCase.Custom("POST", "/api/probe/jobs", async (owner, other, cancellationToken) =>
        {
            var id = await SubmitAsync(owner, cancellationToken);

            // 作业按参数里的租户重建上下文：任务只落在提交人租户，处理器看到的也是该租户
            var finished = await WaitFinishedAsync(owner, id, cancellationToken);
            finished.GetProperty("status").GetString().ShouldBe("succeeded");
            finished.GetProperty("result").GetString()!.ShouldContain(owner.TenantId.ToString());
            using var foreign = await other.SendAsync(HttpMethod.Get, $"{Jobs}/{id}", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.NotListed("GET", Jobs + "/", async (owner, cancellationToken) =>
        {
            var id = await SubmitAsync(owner, cancellationToken);
            return new CrossTenantRequest(Jobs + "/", Marker: id.ToString());
        }),

        CrossTenantCase.NotFound("GET", Jobs + "/{id:guid}", async (owner, cancellationToken) =>
            new CrossTenantRequest($"{Jobs}/{await SubmitAsync(owner, cancellationToken)}")),

        // 任务可能已经跑完（422），所以本租户只要求「不是 404」；其他租户必须是 404
        CrossTenantCase.Custom("POST", Jobs + "/{id:guid}/cancel", async (owner, other, cancellationToken) =>
        {
            var id = await SubmitAsync(owner, cancellationToken);

            using var foreign = await other.SendAsync(HttpMethod.Post, $"{Jobs}/{id}/cancel", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            using var own = await owner.SendAsync(HttpMethod.Post, $"{Jobs}/{id}/cancel", null, cancellationToken);
            own.StatusCode.ShouldNotBe(HttpStatusCode.NotFound);
        }),

        CrossTenantCase.Custom("GET", Jobs + "/{id:guid}/download", async (owner, other, cancellationToken) =>
        {
            var id = await SubmitAsync(owner, cancellationToken);
            await WaitFinishedAsync(owner, id, cancellationToken);

            using var foreign = await other.SendAsync(HttpMethod.Get, $"{Jobs}/{id}/download", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var own = await owner.GetAsync<JsonElement>($"{Jobs}/{id}/download", cancellationToken);
            own.GetProperty("fileName").GetString().ShouldBe("probe.txt");
            own.GetProperty("url").GetString()!.ShouldContain($"jobs/{owner.TenantId:N}/");
        }),

        CrossTenantCase.Custom("DELETE", Jobs + "/{id:guid}", async (owner, other, cancellationToken) =>
        {
            var id = await SubmitAsync(owner, cancellationToken);
            await WaitFinishedAsync(owner, id, cancellationToken);

            using var foreign = await other.SendAsync(HttpMethod.Delete, $"{Jobs}/{id}", null, cancellationToken);
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            using var own = await owner.SendAsync(HttpMethod.Delete, $"{Jobs}/{id}", null, cancellationToken);
            own.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }),
    ];

    private static async Task<Guid> SubmitAsync(TenantClient client, CancellationToken cancellationToken)
    {
        var created = await client.PostAsync<JsonElement>("/api/probe/jobs", new { }, cancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    /// <summary>轮询到任务进入终态（测试宿主进程内执行，通常几十毫秒）。</summary>
    private static async Task<JsonElement> WaitFinishedAsync(TenantClient client, Guid id, CancellationToken cancellationToken)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(15);
        while (true)
        {
            var task = await client.GetAsync<JsonElement>($"{Jobs}/{id}", cancellationToken);
            if (task.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled")
            {
                return task;
            }

            (TimeProvider.System.GetUtcNow() < deadline).ShouldBeTrue("任务在 15 秒内没有结束");
            await Task.Delay(50, cancellationToken);
        }
    }
}
