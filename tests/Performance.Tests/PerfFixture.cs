using System.Net;
using System.Net.Http.Json;
using Platform.Testing;

[assembly: AssemblyFixture(typeof(Performance.Tests.PerfFixture))]

// 计时用例必须串行，互不抢占 CPU 与数据库
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace Performance.Tests;

/// <summary>
/// 真实宿主 + PostgreSQL（Testcontainers）；被测租户有 <see cref="PerfSettings.Rows"/> 行物料与 10 个自定义字段，
/// 另一个租户有 <see cref="PerfSettings.NoiseRows"/> 行。未开启（MES_RUN_PERF≠1）时不启动容器也不造数。
/// </summary>
public sealed class PerfFixture : IAsyncLifetime
{
    private const string FieldsPath = "/api/kernel/business-objects/basedata.material/fields";

    private MesHostFactory<Program>? _factory;

    public MesPostgresDatabase Database { get; } = new();

    public Guid TenantId { get; } = Guid.CreateVersion7();

    /// <summary>各场景的结果，夹具销毁时写报告。</summary>
    public List<ScenarioResult> Results { get; } = [];

    public TimeSpan SeedDuration { get; private set; }

    public async ValueTask InitializeAsync()
    {
        if (!PerfSettings.Enabled)
        {
            return;
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        await Database.StartAsync(cancellationToken);
        _factory = new MesHostFactory<Program>(Database);
        await _factory.CreateTenantTablesAsync(cancellationToken);

        using (var client = CreateClient())
        {
            foreach (var field in MaterialSeeder.CustomFields)
            {
                using var response = await client.PostAsJsonAsync(FieldsPath, field, cancellationToken);
                if (response.StatusCode != HttpStatusCode.Created)
                {
                    throw new InvalidOperationException($"新增自定义字段失败：{await response.Content.ReadAsStringAsync(cancellationToken)}");
                }
            }
        }

        var started = TimeProvider.System.GetTimestamp();
        await MaterialSeeder.SeedAsync(Database.SuperuserConnectionString, TenantId, PerfSettings.Rows, seed: 20261211, cancellationToken);
        await MaterialSeeder.SeedAsync(Database.SuperuserConnectionString, Guid.CreateVersion7(), PerfSettings.NoiseRows, seed: 7, cancellationToken);
        await MaterialSeeder.AnalyzeAsync(Database.SuperuserConnectionString, cancellationToken);
        SeedDuration = TimeProvider.System.GetElapsedTime(started);
    }

    public async ValueTask DisposeAsync()
    {
        if (Results.Count > 0)
        {
            await File.WriteAllTextAsync(PerfSettings.ReportPath, PerfReport.Render(Results, SeedDuration));
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (PerfSettings.Enabled)
        {
            await Database.DisposeAsync();
        }
    }

    public HttpClient CreateClient() =>
        (_factory ?? throw new InvalidOperationException("性能夹具未初始化（MES_RUN_PERF≠1）。"))
            .CreateTenantClient(TenantId, Guid.CreateVersion7());
}
