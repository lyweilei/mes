using System.Net.Http.Json;

namespace TenantIsolation.Tests.Framework;

/// <summary>以某个租户、某个用户身份调用宿主。</summary>
public sealed class TenantClient(Guid tenantId, Guid userId, HttpClient httpClient) : IDisposable
{
    public Guid TenantId { get; } = tenantId;

    public Guid UserId { get; } = userId;

    public HttpClient Http { get; } = httpClient;

    /// <summary>发送请求；<paramref name="body"/> 不为空时以 JSON 发送。</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        return await Http.SendAsync(request, cancellationToken);
    }

    /// <summary>POST JSON 并读取响应；非 2xx 时抛出，便于在准备数据阶段尽早失败。</summary>
    public async Task<T> PostAsync<T>(string path, object body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken))
            ?? throw new InvalidOperationException($"POST {path} 返回了空响应。");
    }

    /// <summary>GET 并读取响应；非 2xx 时抛出。</summary>
    public async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken))
            ?? throw new InvalidOperationException($"GET {path} 返回了空响应。");
    }

    public void Dispose() => Http.Dispose();
}
