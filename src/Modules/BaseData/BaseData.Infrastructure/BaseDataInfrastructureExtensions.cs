using BaseData.Application.Departments;
using BaseData.Application.Materials;
using BaseData.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data;

namespace BaseData.Infrastructure;

/// <summary>基础资料模块的基础设施装配，由 <c>BaseDataModule.RegisterServices</c> 调用。</summary>
public static class BaseDataInfrastructureExtensions
{
    public static IServiceCollection AddBaseDataInfrastructure(this IServiceCollection services)
    {
        services.AddTenantDbContext<BaseDataDbContext>(BaseDataDbContext.SchemaName);
        services.AddScoped<IMaterialRepository, MaterialRepository>();
        services.AddScoped<IDepartmentRepository, DepartmentRepository>();
        services.AddScoped<IDepartmentUserDirectory, NoUserDirectory>();
        return services;
    }
}
