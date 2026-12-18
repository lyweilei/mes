using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data;
using Sample.Application.Vouchers;
using Sample.Infrastructure.Persistence;

namespace Sample.Infrastructure;

/// <summary>样例模块的基础设施装配，由 <c>SampleModule.RegisterServices</c> 调用。</summary>
public static class SampleInfrastructureExtensions
{
    public static IServiceCollection AddSampleInfrastructure(this IServiceCollection services)
    {
        services.AddTenantDbContext<SampleDbContext>(SampleDbContext.SchemaName);
        services.AddScoped<IVoucherRepository, VoucherRepository>();
        return services;
    }
}
