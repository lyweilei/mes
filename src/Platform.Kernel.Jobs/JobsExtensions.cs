using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Platform.Kernel.Data;
using Platform.Kernel.Jobs.Persistence;

namespace Platform.Kernel.Jobs;

/// <summary>任务中心的装配（BE-301）。</summary>
public static class JobsExtensions
{
    /// <summary>Hangfire 的 schema（归应用角色所有，由框架自建表，规范 06 §1）。</summary>
    public const string HangfireSchema = "hangfire";

    /// <summary>
    /// 注册任务中心：任务记录上下文（<c>kernel</c> schema）、<see cref="IJobCenter"/>、Hangfire 存储与服务器。
    /// 宿主在 <c>AddKernelData</c> 之后调用一次；<c>Testing</c> 与 <c>OpenApiGeneration</c> 环境默认进程内执行（<c>Jobs:Mode=Inline</c>），不连 Hangfire 存储。
    /// </summary>
    public static IServiceCollection AddKernelJobs(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddOptions<JobOptions>().Bind(configuration.GetSection(JobOptions.SectionName))
            .Validate(options => options.Mode is JobOptions.ModeHangfire or JobOptions.ModeInline, "Jobs:Mode 只能是 Hangfire 或 Inline")
            .Validate(options => options.WorkerCount is >= 1 and <= 64, "Jobs:WorkerCount 必须在 1 到 64 之间")
            .Validate(options => options.RetentionDays >= 1, "Jobs:RetentionDays 至少为 1")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddTenantDbContext<JobDbContext>(JobDbContext.SchemaName);
        services.TryAddScoped<JobTaskService>();
        services.TryAddScoped<IJobCenter>(provider => provider.GetRequiredService<JobTaskService>());
        services.TryAddScoped<JobExecutor>();
        services.TryAddScoped<JobRunner>();

        var mode = configuration[$"{JobOptions.SectionName}:Mode"]
            ?? (environment.IsEnvironment("Testing") || environment.IsEnvironment("OpenApiGeneration") ? JobOptions.ModeInline : JobOptions.ModeHangfire);
        services.PostConfigure<JobOptions>(options => options.Mode = mode);
        if (string.Equals(mode, JobOptions.ModeInline, StringComparison.Ordinal))
        {
            services.TryAddSingleton<IJobDispatcher, InlineJobDispatcher>();
            return services;
        }

        var connectionString = configuration.GetConnectionString(KernelDataServiceCollectionExtensions.AppConnectionStringName)
            ?? throw new InvalidOperationException($"缺少连接串 ConnectionStrings:{KernelDataServiceCollectionExtensions.AppConnectionStringName}。");
        var workerCount = configuration.GetValue($"{JobOptions.SectionName}:WorkerCount", new JobOptions().WorkerCount);

        // 存储在首次解析时才连接并建表（作用域内的 IBackgroundJobClient / 服务器启动），构建宿主本身不连数据库
        services.AddHangfire((_, hangfire) => hangfire
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                storage => storage.UseNpgsqlConnection(connectionString),
                new PostgreSqlStorageOptions { SchemaName = HangfireSchema, PrepareSchemaIfNecessary = true }));
        services.AddHangfireServer(server =>
        {
            server.WorkerCount = workerCount;
            server.ServerName = $"mes-{Environment.MachineName}";
        });
        services.TryAddSingleton<IJobDispatcher, HangfireJobDispatcher>();
        return services;
    }

    /// <summary>映射任务中心接口：<c>/api/kernel/jobs/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelJobs(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapJobs();
        return endpoints;
    }
}
