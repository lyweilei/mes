using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>
/// 豁免接口的复核（QA-401）：覆盖检查只保证「每个接口要么有跨租户用例、要么写明豁免」，豁免本身没人验证。
/// 这里补两道关：① 豁免清单锁定，新增豁免必须改本文件并经评审；② 平台层与受保护的豁免接口必须挡住租户令牌和匿名访问。
/// </summary>
public class ExemptEndpointTests(IsolationHostFixture fixture)
{
    /// <summary>已评审的豁免接口（不含测试探针）：新增豁免须在这里登记并写进评审记录，不要为了让测试通过而随手加。</summary>
    private static readonly string[] _approved =
    [
        "* /api/kernel/messages/hub",
        "* /api/kernel/messages/hub/negotiate",
        "* /health",
        "DELETE /api/auth/sessions/",
        "DELETE /api/auth/sessions/{id:guid}",
        "GET /api/auth/me",
        "GET /api/auth/sessions/",
        "GET /api/auth/wechat/authorize",
        "GET /ops-api/auth/wechat/authorize",
        "GET /api/basedata/boms/actions",
        "GET /api/basedata/materials/actions",
        "GET /api/basedata/routings/actions",
        "GET /api/kernel/business-objects",
        "GET /api/kernel/features",
        "GET /api/kernel/imports/objects",
        "GET /api/kernel/menus",
        "GET /api/kernel/permissions/catalog",
        "GET /api/kernel/permissions/me",
        "GET /api/kernel/print/objects",
        "GET /api/kernel/reference-targets",
        "GET /openapi/{documentName}.json",
        "GET /ops-api/accounts/",
        "GET /ops-api/audit-logs",
        "GET /ops-api/auth/me",
        "GET /ops-api/config-packages",
        "GET /ops-api/config-packages/{id:guid}",
        "GET /ops-api/config-packages/{id:guid}/versions/{version:int}/content",
        "GET /ops-api/modules",
        "GET /ops-api/tenants",
        "GET /ops-api/tenants/{id:guid}",
        "GET /ops-api/tenants/{id:guid}/business-license",
        "GET /ops-api/tenants/{id:guid}/usage",
        "GET /ops-api/usage",
        "POST /api/auth/password/reset",
        "POST /api/auth/sms-codes",
        "POST /api/auth/token",
        "POST /api/kernel/tenant-export/",
        "POST /api/kernel/tenant-export/verification-codes",
        "POST /ops-api/accounts/",
        "POST /ops-api/accounts/{id:guid}/disable",
        "POST /ops-api/accounts/{id:guid}/enable",
        "POST /ops-api/auth/password/reset",
        "POST /ops-api/auth/sms-codes",
        "POST /ops-api/auth/token",
        "POST /ops-api/config-packages/export",
        "POST /ops-api/config-packages/upload",
        "POST /ops-api/config-packages/{id:guid}/publish",
        "POST /ops-api/config-packages/{id:guid}/unpublish",
        "POST /ops-api/config-packages/{id:guid}/versions/{version:int}/apply",
        "POST /ops-api/config-packages/{id:guid}/versions/{version:int}/diff",
        "POST /ops-api/tenants",
        "POST /ops-api/tenants/business-license",
        "POST /ops-api/tenants/sync-init-data",
        "POST /ops-api/tenants/{id:guid}/disable",
        "POST /ops-api/tenants/{id:guid}/enable",
        "POST /ops-api/tenants/{id:guid}/extend",
        "POST /ops-api/tenants/{id:guid}/provision",
        "POST /ops-api/tenants/{id:guid}/sync-init-data",
        "POST /ops-api/usage/collect",
        "PUT /api/auth/password",
        "PUT /ops-api/auth/password",
        "PUT /ops-api/tenants/{id:guid}/features",
        "PUT /ops-api/tenants/{id:guid}/modules",
        "PUT /ops-api/tenants/{id:guid}/user-limit",
    ];

    /// <summary>允许匿名访问的豁免接口：登录链路、健康检查、接口文档、实时推送握手（连接时校验令牌）。</summary>
    private static readonly string[] _anonymous =
    [
        "POST /api/auth/sms-codes",
        "POST /api/auth/token",
        "POST /api/auth/password/reset",
        "GET /api/auth/wechat/authorize",
        "GET /ops-api/auth/wechat/authorize",
        "POST /ops-api/auth/sms-codes",
        "POST /ops-api/auth/token",
        "POST /ops-api/auth/password/reset",
        "* /health",
        "GET /openapi/{documentName}.json",
        "* /api/kernel/messages/hub",
        "* /api/kernel/messages/hub/negotiate",
    ];

    private IEnumerable<EndpointInfo> Exempt => EndpointCoverage.FromDataSource(fixture.Services.GetRequiredService<EndpointDataSource>())
        .Where(endpoint => endpoint.IsExempt && !endpoint.Key.RoutePattern.StartsWith("/api/probe/", StringComparison.Ordinal));

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void ExemptEndpoints_MatchTheReviewedList()
    {
        var actual = Exempt.Select(endpoint => endpoint.Key.ToString()).Order(StringComparer.Ordinal).ToArray();

        actual.ShouldBe(_approved.Order(StringComparer.Ordinal).ToArray(), "豁免接口清单变了：新增豁免要说明为什么不访问租户数据并经评审，再更新 _approved");
    }

    [Fact]
    public void ExemptEndpoints_HaveASpecificReason()
    {
        // 复制粘贴的泛泛理由等于没写：同一条理由不能被「读写租户数据」类接口共用，这里只挡空与过短
        Exempt.Where(endpoint => endpoint.ExemptReason!.Trim().Length < 10).ShouldBeEmpty();
    }

    [Fact]
    public async Task ProtectedExemptEndpoints_RejectAnonymousCallers()
    {
        using var http = new HttpClient(fixture.CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        var failures = new List<string>();
        foreach (var endpoint in Protected())
        {
            using var response = await SendAsync(http, endpoint.Key);
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                failures.Add($"{endpoint.Key} → {(int)response.StatusCode}");
            }
        }

        failures.ShouldBeEmpty("以下受保护的豁免接口匿名可访问（应为 401）");
    }

    [Fact]
    public async Task OpsEndpoints_RejectTenantTokens()
    {
        // 租户用户（含租户管理员）的令牌不带运营角色：运营后台接口必须拒绝，否则租户能操作平台层数据
        using var tenant = fixture.CreateClient(Guid.CreateVersion7());
        var failures = new List<string>();
        foreach (var endpoint in Protected().Where(item => item.Key.RoutePattern.StartsWith("/ops-api/", StringComparison.Ordinal)))
        {
            using var response = await SendAsync(tenant.Http, endpoint.Key);
            if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized))
            {
                failures.Add($"{endpoint.Key} → {(int)response.StatusCode}");
            }
        }

        failures.ShouldBeEmpty("以下运营后台接口接受了租户令牌（应为 401 / 403）");
    }

    private IEnumerable<EndpointInfo> Protected() => Exempt.Where(endpoint => !_anonymous.Contains(endpoint.Key.ToString()));

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, EndpointKey key)
    {
        var path = System.Text.RegularExpressions.Regex.Replace(key.RoutePattern, @"\{[^}]*:int\}", "1");
        path = System.Text.RegularExpressions.Regex.Replace(path, @"\{[^}]*\}", Guid.CreateVersion7().ToString());
        using var request = new HttpRequestMessage(new HttpMethod(key.Method == "*" ? "GET" : key.Method), new Uri(path, UriKind.Relative));
        if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Delete)
        {
            // 表单上传接口按内容类型路由：不带 multipart 会在认证之前就被 415 挡掉，测不到 401 / 403
            request.Content = key.RoutePattern.EndsWith("/business-license", StringComparison.Ordinal)
                ? new MultipartFormDataContent()
                : JsonContent.Create(new { });
        }

        return await http.SendAsync(request, CancellationToken);
    }
}
