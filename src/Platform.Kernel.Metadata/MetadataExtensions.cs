using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Metadata.Forms;
using Platform.Kernel.Metadata.Lists;
using Platform.Kernel.Metadata.Persistence;
using Platform.Kernel.Metadata.Views;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Metadata;

/// <summary>元数据内核的装配（BE-008）。</summary>
public static class MetadataExtensions
{
    /// <summary>内核接口的路由前缀（ADR 0004 #13：内核能力不属于任何业务模块）。</summary>
    public const string RoutePrefix = "/api/kernel";

    /// <summary>
    /// 注册业务对象注册表、元数据上下文（<c>kernel</c> schema）、<see cref="IObjectFieldProvider"/>。
    /// 宿主在 <c>AddKernelData</c> 与 <c>AddAppModules</c> 之后调用一次。
    /// </summary>
    public static IServiceCollection AddKernelMetadata(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ListTotalCache>();
        services.TryAddSingleton<BusinessObjectRegistry>();
        services.TryAddSingleton<IBusinessObjectRegistry>(provider => provider.GetRequiredService<BusinessObjectRegistry>());
        services.AddTenantDbContext<MetadataDbContext>(MetadataDbContext.SchemaName);
        services.TryAddScoped<FieldDefinitionService>();
        services.TryAddScoped<Views.ListViewService>();
        services.TryAddScoped<FormDefinitionService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, FieldConfigSection>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, FormConfigSection>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, ViewConfigSection>());
        services.TryAddScoped<Platform.Kernel.Forms.IFormLayoutProvider>(provider => provider.GetRequiredService<FormDefinitionService>());
        services.TryAddScoped<IObjectFieldProvider>(provider => provider.GetRequiredService<FieldDefinitionService>());
        // 没有装配权限内核（AddKernelPermissions 会替换它）时字段不受限
        services.TryAddScoped<Platform.Kernel.Permissions.IFieldAccessProvider, UnrestrictedFieldAccessProvider>();
        services.TryAddScoped<DynamicListService>();
        services.TryAddScoped<IDynamicListService>(provider => provider.GetRequiredService<DynamicListService>());
        services.TryAddScoped<Platform.Kernel.Lists.IListSchemaProvider>(provider => provider.GetRequiredService<DynamicListService>());
        services.TryAddScoped<Platform.Kernel.Lists.IListRowSource>(provider => provider.GetRequiredService<DynamicListService>());
        return services;
    }

    /// <summary>
    /// 映射字段管理接口（F-K01）：
    /// <c>GET /api/kernel/business-objects</c>、
    /// <c>GET|POST /api/kernel/business-objects/{objectCode}/fields</c>、
    /// <c>GET|PUT|DELETE /api/kernel/business-objects/{objectCode}/fields/{fieldKey}</c>（自定义字段键为 <c>ext.{编码}</c>）。
    /// </summary>
    public static IEndpointRouteBuilder MapKernelMetadata(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(RoutePrefix).WithTags("kernel");
        group.MapListSchemas();
        group.MapListViews();
        group.MapFormDefinitions();
        group.MapMenus();

        group.MapGet("/features", async (ITenantContext tenant, ITenantFeatures features, CancellationToken cancellationToken) =>
                Results.Ok(tenant.TenantId is { } tenantId
                    ? (await features.GetEnabledAsync(tenantId, cancellationToken).ConfigureAwait(false)).Order(StringComparer.Ordinal).ToList()
                    : []))
            .RequireAuthorization()
            .WithName("ListEnabledFeatures")
            .WithSummary("当前租户已开启的功能开关（BE-403）")
            .Produces<List<string>>()
            .ExemptFromTenantIsolation("只返回当前令牌所属租户的开关键，由租户上下文决定，不接收租户参数");

        group.MapGet("/business-objects", (IBusinessObjectRegistry registry) =>
                Results.Ok(registry.All.Select(item => new BusinessObjectDto(item.Code)).ToList()))
            .RequireAuthorization()
            .WithName("ListBusinessObjects")
            .WithSummary("业务对象清单")
            .Produces<List<BusinessObjectDto>>()
            .ExemptFromTenantIsolation("业务对象由各模块在代码中声明，所有租户相同，不访问租户数据");

        group.MapGet("/reference-targets", (BusinessObjectRegistry registry) =>
                Results.Ok(registry.ReferenceTargets.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)
                    .Select(item => new ReferenceTargetDto(item.ObjectCode, item.LookupUrl)).ToList()))
            .RequireAuthorization()
            .WithName("ListReferenceTargets")
            .WithSummary("自定义引用字段可指向的业务对象")
            .Produces<List<ReferenceTargetDto>>()
            .ExemptFromTenantIsolation("引用目标由各模块在代码中声明，所有租户相同，不访问租户数据");

        var businessObject = group.MapGroup("/business-objects/{objectCode}");

        businessObject.MapGet("/fields", async (string objectCode, FieldDefinitionService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListFields")
            .WithSummary("业务对象的字段清单（预置 + 自定义）")
            .Produces<List<FieldDefinitionDto>>();

        businessObject.MapGet("/fields/{fieldKey}", async (string objectCode, string fieldKey, FieldDefinitionService service, CancellationToken cancellationToken) =>
            (await service.GetFieldAsync(objectCode, fieldKey, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetField")
            .WithSummary("单个字段")
            .Produces<FieldDefinitionDto>();

        businessObject.MapPost("/fields", async (string objectCode, CreateCustomFieldRequest request, FieldDefinitionService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(objectCode, request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"{RoutePrefix}/business-objects/{objectCode}/fields/{created.Key}", created)))
            .RequirePermission(KernelPermissions.FieldManage)
            .WithName("CreateCustomField")
            .WithSummary("新增自定义字段")
            .Produces<FieldDefinitionDto>(StatusCodes.Status201Created);

        businessObject.MapPut("/fields/{fieldKey}", async (string objectCode, string fieldKey, UpdateCustomFieldRequest request, FieldDefinitionService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(objectCode, fieldKey, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FieldManage)
            .WithName("UpdateField")
            .WithSummary("修改字段")
            .Produces<FieldDefinitionDto>();

        businessObject.MapDelete("/fields/{fieldKey}", async (string objectCode, string fieldKey, FieldDefinitionService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(objectCode, fieldKey, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.FieldManage)
            .WithName("DeleteCustomField")
            .WithSummary("删除自定义字段（只做标记，编码不复用）")
            .Produces(StatusCodes.Status204NoContent);

        group.MapFormSchemas();

        return endpoints;
    }
}

/// <summary>字段不受限的默认实现，仅在没有权限内核时使用（如只装配元数据内核的测试）。</summary>
internal sealed class UnrestrictedFieldAccessProvider : Platform.Kernel.Permissions.IFieldAccessProvider
{
    public Task<Platform.Kernel.Permissions.FieldAccess> GetAsync(string objectCode, CancellationToken cancellationToken) =>
        Task.FromResult(Platform.Kernel.Permissions.FieldAccess.Unrestricted);
}
