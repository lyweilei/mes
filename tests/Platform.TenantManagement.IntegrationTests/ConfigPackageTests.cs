using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;

namespace Platform.TenantManagement.IntegrationTests;

/// <summary>配置包（BE-406，PRD F-O05）：从一个租户导出、导入前对比差异、确认后导入另一个租户、发布为行业模板、开通时选用。</summary>
public sealed class ConfigPackageTests(TenantHostFixture fixture)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static long _phoneSeed = 3_700_000_000;
    private static long _codeSeed;
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static readonly string[] _rolePermissions = ["kernel.role.view"];

    private const string RoleName = "质检员";
    private const string NumberingObject = "basedata.defect_item";
    private const string FlowObject = "basedata.bom";

    private static string NextPhone() => $"1{Interlocked.Increment(ref _phoneSeed):D10}";

    private static string NextCode() => $"pkg-{Interlocked.Increment(ref _codeSeed)}-{Guid.CreateVersion7():N}"[..30];

    private async Task<TenantDto> NewTenantAsync(string? package = null)
    {
        using var client = fixture.CreateOperatorClient();
        var request = new CreateTenantRequest("配置包测试工厂", "F" + Guid.CreateVersion7().ToString("N")[^12..], "配置包测试工厂", null, null, null, null, null, NextPhone(), [], 20, package, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var response = await client.PostAsJsonAsync("/ops-api/tenants", request, _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<TenantDto>(_json, CancellationToken))!;
    }

    private async Task<HttpClient> AdminClientAsync(Guid tenantId)
    {
        var adminId = await fixture.WithSystemAsync(db => db.Database
            .SqlQuery<Guid>($"SELECT user_id AS \"Value\" FROM platform.tenant_user_account WHERE tenant_id = {tenantId}")
            .SingleAsync(CancellationToken));
        return fixture.CreateTenantClient(tenantId, adminId);
    }

    /// <summary>在租户里配置：一个自定义角色、一个自定义字段、一条编码规则、BOM 审批流（角色节点）。返回角色 ID。</summary>
    private async Task<Guid> SeedConfigAsync(Guid tenantId)
    {
        using var client = await AdminClientAsync(tenantId);

        var role = await client.PostAsJsonAsync(
            "/api/kernel/roles",
            new { name = RoleName, description = "负责检验", defaultScope = "department", permissions = _rolePermissions },
            _json,
            CancellationToken);
        role.StatusCode.ShouldBe(HttpStatusCode.Created, await role.Content.ReadAsStringAsync(CancellationToken));
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>(_json, CancellationToken)).GetProperty("id").GetGuid();

        var field = await client.PostAsJsonAsync(
            "/api/kernel/business-objects/basedata.material/fields",
            new { code = "color", type = "text", name = "颜色", filterable = true },
            _json,
            CancellationToken);
        field.StatusCode.ShouldBe(HttpStatusCode.Created, await field.Content.ReadAsStringAsync(CancellationToken));

        var rule = await client.PutAsJsonAsync(
            $"/api/kernel/numbering/objects/{NumberingObject}/rule",
            new
            {
                mode = "auto",
                segments = new object[]
                {
                    new { kind = "prefix", text = "DF" },
                    new { kind = "serial", length = 4, start = 1, reset = "never" },
                },
            },
            _json,
            CancellationToken);
        rule.StatusCode.ShouldBe(HttpStatusCode.OK, await rule.Content.ReadAsStringAsync(CancellationToken));

        var flow = await client.PutAsJsonAsync(
            $"/api/kernel/approval/flows/{FlowObject}",
            new { isEnabled = true, nodes = new object[] { new { kind = "role", signMode = "any", roleId } } },
            _json,
            CancellationToken);
        flow.StatusCode.ShouldBe(HttpStatusCode.OK, await flow.Content.ReadAsStringAsync(CancellationToken));
        return roleId;
    }

    private async Task<ConfigPackageDto> ExportAsync(Guid tenantId, string code)
    {
        using var ops = fixture.CreateOperatorClient();
        var response = await ops.PostAsJsonAsync("/ops-api/config-packages/export", new ExportConfigPackageRequest(tenantId, code, "机加工模板", "测试", "v1"), _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<ConfigPackageDto>(_json, CancellationToken))!;
    }

    private async Task<ConfigDiffDto> DiffAsync(Guid packageId, int version, Guid tenantId)
    {
        using var ops = fixture.CreateOperatorClient();
        var response = await ops.PostAsJsonAsync($"/ops-api/config-packages/{packageId}/versions/{version}/diff", new ConfigDiffRequest(tenantId), _json, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return (await response.Content.ReadFromJsonAsync<ConfigDiffDto>(_json, CancellationToken))!;
    }

    private async Task<JsonElement> RoleOfAsync(Guid tenantId, string name)
    {
        using var client = await AdminClientAsync(tenantId);
        var roles = await client.GetFromJsonAsync<List<JsonElement>>("/api/kernel/roles", _json, CancellationToken);
        return roles!.Single(item => item.GetProperty("name").GetString() == name);
    }

    [Fact]
    public async Task Export_CapturesConfigurationWithoutBusinessDataOrIds()
    {
        var source = await NewTenantAsync();
        var roleId = await SeedConfigAsync(source.Id);

        var package = await ExportAsync(source.Id, NextCode());

        package.LatestVersion.ShouldBe(1);
        package.PublishedVersion.ShouldBeNull();
        var version = package.Versions.Single();
        version.SourceTenantId.ShouldBe(source.Id);
        var counts = version.Sections.ToDictionary(item => item.Code, item => item.Count);
        counts["roles"].ShouldBe(1);
        counts["fields"].ShouldBe(1);
        counts["numbering"].ShouldBe(1);
        counts["approval"].ShouldBe(1);

        using var ops = fixture.CreateOperatorClient();
        var content = await ops.GetStringAsync($"/ops-api/config-packages/{package.Id}/versions/1/content", CancellationToken);
        // 角色在包里用可移植的名称引用，租户私有的 ID 不进包
        content.ShouldContain($"role:{RoleName}");
        content.ShouldNotContain(roleId.ToString());
        content.ShouldNotContain(source.Id.ToString());
    }

    [Fact]
    public async Task Diff_ThenApply_RecreatesConfigurationInAnotherTenant_AndIsIdempotent()
    {
        var source = await NewTenantAsync();
        var sourceRoleId = await SeedConfigAsync(source.Id);
        var package = await ExportAsync(source.Id, NextCode());
        var target = await NewTenantAsync();

        var diff = await DiffAsync(package.Id, 1, target.Id);
        diff.Added.ShouldBeGreaterThanOrEqualTo(4);
        diff.Changed.ShouldBe(0);
        diff.Sections.Single(section => section.Code == "roles").Items.Single().Status.ShouldBe("added");

        // 预览不改任何数据
        (await DiffAsync(package.Id, 1, target.Id)).Digest.ShouldBe(diff.Digest);

        using var ops = fixture.CreateOperatorClient();
        var applied = await ops.PostAsJsonAsync(
            $"/ops-api/config-packages/{package.Id}/versions/1/apply", new ApplyConfigPackageRequest(target.Id, diff.Digest), _json, CancellationToken);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(CancellationToken));
        (await applied.Content.ReadFromJsonAsync<ConfigApplyDto>(_json, CancellationToken))!.Created.ShouldBeGreaterThanOrEqualTo(4);

        // 导入后与源租户一致：再对比没有任何差异
        var after = await DiffAsync(package.Id, 1, target.Id);
        after.Added.ShouldBe(0);
        after.Changed.ShouldBe(0);

        // 目标租户里有了自己的角色（ID 与源租户不同），审批流的角色节点指向它
        var role = await RoleOfAsync(target.Id, RoleName);
        var targetRoleId = role.GetProperty("id").GetGuid();
        targetRoleId.ShouldNotBe(sourceRoleId);
        using var targetClient = await AdminClientAsync(target.Id);
        var flow = await targetClient.GetFromJsonAsync<JsonElement>($"/api/kernel/approval/flows/{FlowObject}", _json, CancellationToken);
        flow.GetProperty("isEnabled").GetBoolean().ShouldBeTrue();
        flow.GetProperty("nodes")[0].GetProperty("roleId").GetGuid().ShouldBe(targetRoleId);
        var numbering = await targetClient.GetFromJsonAsync<JsonElement>($"/api/kernel/numbering/objects/{NumberingObject}", _json, CancellationToken);
        numbering.GetProperty("isConfigured").GetBoolean().ShouldBeTrue();
        var fields = await targetClient.GetFromJsonAsync<List<JsonElement>>("/api/kernel/business-objects/basedata.material/fields", _json, CancellationToken);
        fields!.ShouldContain(item => item.GetProperty("key").GetString() == "ext.color");

        // 导入留下记录
        var detail = await ops.GetFromJsonAsync<ConfigPackageDto>($"/ops-api/config-packages/{package.Id}", _json, CancellationToken);
        detail!.Applications.ShouldContain(item => item.TenantId == target.Id && item.Via == "manual");
    }

    [Fact]
    public async Task Apply_OverwritesChangedItems_ButNeverDeletesTargetOnlyConfiguration()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var package = await ExportAsync(source.Id, NextCode());
        var target = await NewTenantAsync();
        await SeedConfigAsync(target.Id);

        // 目标有自己多出来的角色，编码规则也不同
        using (var client = await AdminClientAsync(target.Id))
        {
            (await client.PostAsJsonAsync("/api/kernel/roles", new { name = "仅目标有", permissions = Array.Empty<string>() }, _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Created);
            var current = await client.GetFromJsonAsync<JsonElement>($"/api/kernel/numbering/objects/{NumberingObject}", _json, CancellationToken);
            var changed = await client.PutAsJsonAsync(
                $"/api/kernel/numbering/objects/{NumberingObject}/rule",
                new { mode = "auto", version = current.GetProperty("version").GetInt64(), segments = new object[] { new { kind = "prefix", text = "XX" }, new { kind = "serial", length = 6, start = 1, reset = "never" } } },
                _json,
                CancellationToken);
            changed.StatusCode.ShouldBe(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(CancellationToken));
        }

        var diff = await DiffAsync(package.Id, 1, target.Id);
        var numberingDiff = diff.Sections.Single(section => section.Code == "numbering");
        numberingDiff.Changed.ShouldBe(1);
        diff.Sections.Single(section => section.Code == "roles").Unchanged.ShouldBe(1);

        using var ops = fixture.CreateOperatorClient();
        (await ops.PostAsJsonAsync(
            $"/ops-api/config-packages/{package.Id}/versions/1/apply", new ApplyConfigPackageRequest(target.Id, diff.Digest), _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var targetClient = await AdminClientAsync(target.Id);
        var numbering = await targetClient.GetFromJsonAsync<JsonElement>($"/api/kernel/numbering/objects/{NumberingObject}", _json, CancellationToken);
        numbering.GetProperty("segments")[0].GetProperty("text").GetString().ShouldBe("DF");
        (await RoleOfAsync(target.Id, "仅目标有")).GetProperty("name").GetString().ShouldBe("仅目标有");
    }

    [Fact]
    public async Task Apply_WithStaleDigest_Returns409AndChangesNothing()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var package = await ExportAsync(source.Id, NextCode());
        var target = await NewTenantAsync();
        var diff = await DiffAsync(package.Id, 1, target.Id);

        // 预览之后目标租户自己改了配置：摘要对不上
        using (var client = await AdminClientAsync(target.Id))
        {
            (await client.PostAsJsonAsync("/api/kernel/roles", new { name = RoleName, defaultScope = "all", permissions = Array.Empty<string>() }, _json, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using var ops = fixture.CreateOperatorClient();
        var response = await ops.PostAsJsonAsync(
            $"/ops-api/config-packages/{package.Id}/versions/1/apply", new ApplyConfigPackageRequest(target.Id, diff.Digest), _json, CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ops.config_package.diff_stale");
        using var targetClient = await AdminClientAsync(target.Id);
        var numbering = await targetClient.GetFromJsonAsync<JsonElement>($"/api/kernel/numbering/objects/{NumberingObject}", _json, CancellationToken);
        numbering.GetProperty("isConfigured").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Export_WithExistingCode_AppendsNewVersion_AndPackageCodeIsUnique()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var code = NextCode();
        await ExportAsync(source.Id, code);

        var second = await ExportAsync(source.Id, code);

        second.LatestVersion.ShouldBe(2);
        second.Versions.Select(item => item.Version).ShouldBe([2, 1]);
        using var ops = fixture.CreateOperatorClient();
        (await ops.GetFromJsonAsync<List<ConfigPackageListItemDto>>("/ops-api/config-packages", _json, CancellationToken))!.Count(item => item.Code == code).ShouldBe(1);
    }

    [Fact]
    public async Task PublishedTemplate_IsAppliedWhenProvisioningNewTenant_AndUnpublishedIsRejected()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var code = NextCode();
        var package = await ExportAsync(source.Id, code);
        using var ops = fixture.CreateOperatorClient();

        // 未发布的包不能在开通时选用
        var unpublished = new CreateTenantRequest("未发布", "F" + Guid.CreateVersion7().ToString("N")[^12..], "未发布", null, null, null, null, null, NextPhone(), [], 5, code, "formal", null, TimeProvider.System.GetUtcNow().AddYears(1));
        var rejected = await ops.PostAsJsonAsync("/ops-api/tenants", unpublished, _json, CancellationToken);
        rejected.StatusCode.ShouldBe((HttpStatusCode)422);
        (await rejected.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ops.tenant.config_package_unavailable");

        var published = await ops.PostAsJsonAsync($"/ops-api/config-packages/{package.Id}/publish", new PublishConfigPackageRequest(1), _json, CancellationToken);
        published.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ops.GetFromJsonAsync<List<ConfigPackageListItemDto>>("/ops-api/config-packages?templates=true", _json, CancellationToken))!.ShouldContain(item => item.Code == code && item.PublishedVersion == 1);

        var tenant = await NewTenantAsync(code);

        tenant.ProvisionStatus.ShouldBe(ProvisionStatuses.Succeeded);
        tenant.Steps.ShouldContain(step => step.Key == "config_package" && step.Status == StepStatuses.Succeeded);
        (await RoleOfAsync(tenant.Id, RoleName)).GetProperty("name").GetString().ShouldBe(RoleName);
        var detail = await ops.GetFromJsonAsync<ConfigPackageDto>($"/ops-api/config-packages/{package.Id}", _json, CancellationToken);
        detail!.Applications.ShouldContain(item => item.TenantId == tenant.Id && item.Via == "provision");

        // 取消发布后不能再选用
        (await ops.PostAsync($"/ops-api/config-packages/{package.Id}/unpublish", null, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ops.PostAsJsonAsync("/ops-api/tenants", unpublished with { AdminPhone = NextPhone() }, _json, CancellationToken)).StatusCode.ShouldBe((HttpStatusCode)422);
    }

    [Fact]
    public async Task Upload_AcceptsDownloadedContent_AndRejectsNewerFormat()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var package = await ExportAsync(source.Id, NextCode());
        using var ops = fixture.CreateOperatorClient();
        var content = JsonNode.Parse(await ops.GetStringAsync($"/ops-api/config-packages/{package.Id}/versions/1/content", CancellationToken))!.AsObject();

        var uploaded = await ops.PostAsJsonAsync(
            "/ops-api/config-packages/upload", new UploadConfigPackageRequest(NextCode(), "上传的包", null, null, (JsonObject)content.DeepClone()), _json, CancellationToken);
        uploaded.StatusCode.ShouldBe(HttpStatusCode.Created, await uploaded.Content.ReadAsStringAsync(CancellationToken));
        (await uploaded.Content.ReadFromJsonAsync<ConfigPackageDto>(_json, CancellationToken))!.Versions.Single().SourceTenantId.ShouldBeNull();

        content["formatVersion"] = 99;
        var newer = await ops.PostAsJsonAsync("/ops-api/config-packages/upload", new UploadConfigPackageRequest(NextCode(), "太新", null, null, content), _json, CancellationToken);
        newer.StatusCode.ShouldBe((HttpStatusCode)422);
        (await newer.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ops.config_package.version_incompatible");

        var invalid = await ops.PostAsJsonAsync(
            "/ops-api/config-packages/upload", new UploadConfigPackageRequest(NextCode(), "坏包", null, null, new JsonObject { ["hello"] = "world" }), _json, CancellationToken);
        invalid.StatusCode.ShouldBe((HttpStatusCode)422);
    }

    [Fact]
    public async Task Diff_OfUploadedPackageWhoseKeyDisagreesWithContent_IsRejected()
    {
        var source = await NewTenantAsync();
        await SeedConfigAsync(source.Id);
        var package = await ExportAsync(source.Id, NextCode());
        using var ops = fixture.CreateOperatorClient();
        var content = JsonNode.Parse(await ops.GetStringAsync($"/ops-api/config-packages/{package.Id}/versions/1/content", CancellationToken))!.AsObject();
        content["sections"]!["numbering"]![0]!["key"] = "basedata.unused_key";
        var uploaded = await ops.PostAsJsonAsync("/ops-api/config-packages/upload", new UploadConfigPackageRequest(NextCode(), "改过键", null, null, content), _json, CancellationToken);
        var tampered = (await uploaded.Content.ReadFromJsonAsync<ConfigPackageDto>(_json, CancellationToken))!;
        var target = await NewTenantAsync();

        var response = await ops.PostAsJsonAsync($"/ops-api/config-packages/{tampered.Id}/versions/1/diff", new ConfigDiffRequest(target.Id), _json, CancellationToken);

        response.StatusCode.ShouldBe((HttpStatusCode)422);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain("ops.config_package.version_incompatible");
    }

    [Fact]
    public async Task Export_WithInvalidCodeOrUnknownTenant_IsRejected()
    {
        using var ops = fixture.CreateOperatorClient();

        var invalid = await ops.PostAsJsonAsync("/ops-api/config-packages/export", new ExportConfigPackageRequest(Guid.CreateVersion7(), "Bad Code!", "x", null, null), _json, CancellationToken);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var unknown = await ops.PostAsJsonAsync("/ops-api/config-packages/export", new ExportConfigPackageRequest(Guid.CreateVersion7(), NextCode(), "x", null, null), _json, CancellationToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConfigPackageEndpoints_RequireOperatorAccount()
    {
        using var anonymous = fixture.CreateAnonymousClient();
        using var tenantUser = fixture.CreateTenantClient(Guid.CreateVersion7());

        (await anonymous.GetAsync("/ops-api/config-packages", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await tenantUser.GetAsync("/ops-api/config-packages", CancellationToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
    }
}
