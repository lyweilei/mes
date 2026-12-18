using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace BaseData.IntegrationTests;

/// <summary>
/// 用户接口的测试辅助：用户是 Schema 记录（<c>{ id, values, display, version }</c>，ADR 0087），这里把记录摊平成
/// <c>{ id, version, account, name, phone, departmentIds, status, isEnabled, … }</c>，让用例直接按字段断言。
/// </summary>
internal static class UserTestApi
{
    public const string Users = "/api/basedata/users";

    /// <summary>记录 → 摊平的 JSON（values 的字段提到顶层，补 <c>isEnabled</c>，缺省的 <c>departmentIds</c> 为空数组）。</summary>
    public static JsonObject Flatten(JsonObject record)
    {
        var flat = new JsonObject { ["id"] = record["id"]!.DeepClone(), ["version"] = record["version"]?.DeepClone() };
        foreach (var (key, value) in record["values"]!.AsObject())
        {
            flat[key] = value?.DeepClone();
        }

        flat["departmentIds"] ??= new JsonArray();
        flat["isEnabled"] = flat["status"]?.GetValue<string>() == "active";
        return flat;
    }

    /// <summary>新增用户，期望 201，返回摊平的记录。</summary>
    public static async Task<JsonObject> CreateAsync(
        HttpClient client, string account, string name, string phone, CancellationToken cancellationToken, Guid[]? departmentIds = null, bool isEnabled = true)
    {
        using var response = await client.PostAsJsonAsync(Users, new { values = new { account, name, phone, departmentIds, status = isEnabled ? "active" : "disabled" } }, cancellationToken);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Created, await response.Content.ReadAsStringAsync(cancellationToken));
        return Flatten((await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken)).ShouldNotBeNull());
    }

    /// <summary>读取单个用户（摊平）。</summary>
    public static async Task<JsonObject> GetAsync(HttpClient client, object id, CancellationToken cancellationToken)
    {
        var record = await client.GetFromJsonAsync<JsonObject>($"{Users}/{id}", cancellationToken);
        return Flatten(record.ShouldNotBeNull());
    }

    /// <summary>列表查询（<c>POST /users/query</c>）：按账号升序，返回摊平的行；<paramref name="filters"/> 是契约 §7.2 的筛选条件。</summary>
    public static async Task<List<JsonObject>> QueryAsync(HttpClient client, CancellationToken cancellationToken, params object[] filters)
    {
        var (items, _) = await QueryPageAsync(client, 1, 200, cancellationToken, filters);
        return items;
    }

    public static async Task<(List<JsonObject> Items, int Total)> QueryPageAsync(
        HttpClient client, int page, int pageSize, CancellationToken cancellationToken, params object[] filters)
    {
        using var response = await client.PostAsJsonAsync(
            Users + "/query",
            new { filters, sort = new[] { new { field = "account", direction = "asc" } }, page, pageSize },
            cancellationToken);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK, await response.Content.ReadAsStringAsync(cancellationToken));
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken)).ShouldNotBeNull();
        var items = body["items"]!.AsArray().Select(item => Flatten(item!.AsObject())).ToList();
        return (items, body["total"]!.GetValue<int>());
    }

    public static object Filter(string field, string op, object? value = null) => new { field, @operator = op, value };

    /// <summary>修改请求体：以摊平的用户为底，<paramref name="changes"/> 覆盖字段。</summary>
    public static object UpdateBody(JsonObject user, Action<JsonObject>? changes = null)
    {
        var values = new JsonObject
        {
            ["account"] = user["account"]!.DeepClone(),
            ["name"] = user["name"]!.DeepClone(),
            ["phone"] = user["phone"]!.DeepClone(),
            ["departmentIds"] = user["departmentIds"]!.DeepClone(),
            ["status"] = user["status"]!.DeepClone(),
        };
        changes?.Invoke(values);
        return new JsonObject { ["values"] = values, ["version"] = user["version"]!.DeepClone() };
    }

    /// <summary>修改用户，期望 200，返回摊平的记录。</summary>
    public static async Task<JsonObject> UpdateAsync(HttpClient client, JsonObject user, CancellationToken cancellationToken, Action<JsonObject>? changes = null)
    {
        using var response = await client.PutAsJsonAsync($"{Users}/{user["id"]}", UpdateBody(user, changes), cancellationToken);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK, await response.Content.ReadAsStringAsync(cancellationToken));
        return Flatten((await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken)).ShouldNotBeNull());
    }

    public static Task<HttpResponseMessage> PutAsync(HttpClient client, JsonObject user, CancellationToken cancellationToken, Action<JsonObject>? changes = null) =>
        client.PutAsJsonAsync($"{Users}/{user["id"]}", UpdateBody(user, changes), cancellationToken);

    /// <summary>旧列表形状 <c>{ items: [摊平的用户] }</c>，供只关心行内容的用例。</summary>
    public static async Task<JsonObject> ListAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var items = await QueryAsync(client, cancellationToken);
        return new JsonObject { ["items"] = new JsonArray([.. items.Select(item => (JsonNode)item)]) };
    }

    /// <summary>列表查询的原始响应（只关心状态码 / 权限拒绝的用例）。</summary>
    public static Task<HttpResponseMessage> QueryRawAsync(HttpClient client, CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(Users + "/query", new { page = 1, pageSize = 20 }, cancellationToken);
}
