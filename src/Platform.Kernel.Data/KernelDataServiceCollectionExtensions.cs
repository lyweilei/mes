using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data;

/// <summary>多租户数据层的装配。</summary>
public static class KernelDataServiceCollectionExtensions
{
    /// <summary>应用连接串名（<c>erp_app</c>：非表属主，受 RLS 约束）。</summary>
    public const string AppConnectionStringName = "App";

    /// <summary>平台连接串名（<c>erp_platform</c>：BYPASSRLS，只供 <see cref="SystemDbContext"/>）。</summary>
    public const string PlatformConnectionStringName = "Platform";

    /// <summary>注册租户上下文、两个连接池（应用 / 平台）、租户拦截器与 <see cref="SystemDbContext"/>。宿主调用一次。</summary>
    public static IServiceCollection AddKernelData(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddTenantContext();

        // 数据源包在内部类型里：模块拿不到平台连接（BYPASSRLS），也不能绕过 DbContext 自建应用连接
        services.TryAddSingleton(_ => new AppDataSource(BuildDataSource(configuration, AppConnectionStringName)));
        services.TryAddSingleton(_ => new PlatformDataSource(BuildDataSource(configuration, PlatformConnectionStringName)));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<AmbientTransaction>();
        services.TryAddSingleton<TenantSaveChangesInterceptor>();
        services.TryAddSingleton<AuditSaveChangesInterceptor>();
        services.TryAddSingleton<TenantTransactionInterceptor>();
        services.TryAddSingleton<TenantCommandInterceptor>();

        services.AddDbContext<SystemDbContext>((provider, options) => options
            .UseNpgsql(
                provider.GetRequiredService<PlatformDataSource>().DataSource,
                npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, SystemDbContext.Schema))
            .UseSnakeCaseNamingConvention());

        return services;
    }

    /// <summary>
    /// 注册模块的租户上下文（同时以 schema 为键登记为 <see cref="TenantDbContext"/>）：应用角色连接、租户拦截器（填租户、设 RLS 变量、要求事务）、自动 RLS 的迁移生成器、<c>{schema}.__ef_migrations_history</c>。
    /// 在模块的 <c>IAppModule.RegisterServices</c> 中调用。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="schema">模块 schema，即模块代码。</param>
    public static IServiceCollection AddTenantDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : TenantDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        services.AddDbContext<TContext>((provider, options) =>
            ConfigureTenantDbContext(options, provider.GetRequiredService<AppDataSource>().DataSource, schema)
                .AddInterceptors(
                    provider.GetRequiredService<TenantSaveChangesInterceptor>(),
                    provider.GetRequiredService<AuditSaveChangesInterceptor>(),
                    provider.GetRequiredService<TenantTransactionInterceptor>(),
                    provider.GetRequiredService<TenantCommandInterceptor>()));

        // 按 schema 取模块的租户上下文：内核动态列表（BE-010）在模块自己的连接与事务上执行手写查询，RLS 照常生效
        services.TryAddKeyedScoped<TenantDbContext>(schema, (provider, _) => provider.GetRequiredService<TContext>());

        return services;
    }

    /// <summary>EF 迁移历史表名（docs/standards/06 §8）。</summary>
    internal const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>租户上下文的通用配置（不含拦截器），也供设计时工厂与测试使用。</summary>
    internal static DbContextOptionsBuilder ConfigureTenantDbContext(DbContextOptionsBuilder options, NpgsqlDataSource dataSource, string schema) =>
        options
            .UseNpgsql(dataSource, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema))
            .UseSnakeCaseNamingConvention()
            .ReplaceService<IMigrationsSqlGenerator, TenantMigrationsSqlGenerator>();

    private static NpgsqlDataSource BuildDataSource(IConfiguration configuration, string name)
    {
        var connectionString = configuration.GetConnectionString(name)
            ?? throw new InvalidOperationException($"缺少连接串 ConnectionStrings:{name}。");
        return NpgsqlDataSource.Create(connectionString);
    }

    /// <summary>应用角色连接池。</summary>
    internal sealed class AppDataSource(NpgsqlDataSource dataSource) : IAsyncDisposable, IDisposable
    {
        public NpgsqlDataSource DataSource { get; } = dataSource;

        public void Dispose() => DataSource.Dispose();

        public ValueTask DisposeAsync() => DataSource.DisposeAsync();
    }

    /// <summary>平台角色（BYPASSRLS）连接池，只供 <see cref="SystemDbContext"/>。</summary>
    internal sealed class PlatformDataSource(NpgsqlDataSource dataSource) : IAsyncDisposable, IDisposable
    {
        public NpgsqlDataSource DataSource { get; } = dataSource;

        public void Dispose() => DataSource.Dispose();

        public ValueTask DisposeAsync() => DataSource.DisposeAsync();
    }
}
