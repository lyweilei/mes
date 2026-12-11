using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>
/// 功能权限项的声明与使用要对得上（BE-106）：端点 <c>RequirePermission</c> 的权限项都必须已由模块或内核声明（拼错就永远 403），
/// 基础资料声明的权限项都必须有端点在用（没人拦截的权限项会让角色里的勾选形同虚设）；菜单引用的权限项也必须已声明。
/// </summary>
public class PermissionDeclarationTests(IsolationHostFixture fixture)
{
    private HashSet<string> Required => [.. fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<RequiredPermissionMetadata>())
        .Select(metadata => metadata.Code)];

    private AppModuleCatalog Catalog => fixture.Services.GetRequiredService<AppModuleCatalog>();

    [Fact]
    public void EveryRequiredPermission_IsDeclared()
    {
        var declared = Catalog.Modules.SelectMany(module => module.Permissions).Select(permission => permission.Code)
            .Concat(KernelPermissions.All.Select(permission => permission.Code)).ToHashSet();

        Required.Where(code => !declared.Contains(code)).ShouldBeEmpty("接口要求了未声明的权限项（拼写错误？）");
    }

    [Fact]
    public void EveryBaseDataPermission_IsEnforcedByAnEndpoint()
    {
        var declared = Catalog.Modules.Single(module => module.Code == "basedata").Permissions.Select(permission => permission.Code);

        declared.Where(code => !Required.Contains(code)).ShouldBeEmpty("声明了权限项但没有任何接口校验它");
    }

    [Fact]
    public void PresetRoleReferences_AreKnownPresetKeys()
    {
        var unknown = Catalog.Modules.SelectMany(module => module.Permissions)
            .SelectMany(permission => permission.PresetRoles.Select(key => (permission.Code, Key: key)))
            .Where(pair => !PresetRoles.All.Contains(pair.Key));

        unknown.ShouldBeEmpty();
    }
}
