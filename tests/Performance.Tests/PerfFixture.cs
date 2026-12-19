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

    /// <summary>容量与并发各场景的结果（QA-403）。</summary>
    public List<ScenarioResult> CapacityResults { get; } = [];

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

        if (PerfSettings.CapacityEnabled)
        {
            await SeedCapacityAsync(cancellationToken);
        }
    }

    /// <summary>NF-10 容量数据：BOM 表头与明细（COPY）、用户（走接口，与真实新增一致）。</summary>
    public IReadOnlyList<Guid> BomIds { get; private set; } = [];

    /// <summary>可作为新建 BOM 子件的物料（编码靠后，不与造数的父件重叠）。</summary>
    public IReadOnlyList<Guid> ChildMaterialIds { get; private set; } = [];

    public Guid UnitId { get; private set; }

    public TimeSpan CapacitySeedDuration { get; private set; }

    private async Task SeedCapacityAsync(CancellationToken cancellationToken)
    {
        var started = TimeProvider.System.GetTimestamp();
        await BomSeeder.SeedAsync(Database.SuperuserConnectionString, TenantId, PerfSettings.BomHeaders, PerfSettings.LinesPerBom, seed: 403, cancellationToken);
        BomIds = await BomSeeder.ParentIdsAsync(Database.SuperuserConnectionString, TenantId, 200, cancellationToken);

        await using (var connection = new Npgsql.NpgsqlConnection(Database.SuperuserConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var query = new Npgsql.NpgsqlCommand(
                "SELECT id FROM basedata.material WHERE tenant_id = @tenant ORDER BY code DESC LIMIT 200", connection);
            query.Parameters.AddWithValue("tenant", TenantId);
            var ids = new List<Guid>();
            await using var reader = await query.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetGuid(0));
            }

            ChildMaterialIds = ids;
            await reader.CloseAsync();
            await using var unit = new Npgsql.NpgsqlCommand("SELECT id FROM basedata.unit WHERE tenant_id = @tenant ORDER BY code LIMIT 1", connection);
            unit.Parameters.AddWithValue("tenant", TenantId);
            UnitId = (Guid)(await unit.ExecuteScalarAsync(cancellationToken))!;
        }

        using var client = CreateClient();
        for (var i = 0; i < PerfSettings.Users; i++)
        {
            using var response = await client.PostAsJsonAsync(
                "/api/basedata/users",
                new { values = new { account = $"perf-{i:D5}", name = $"压测用户{i}", phone = $"1{3_000_000_000L + i}" } },
                cancellationToken);
            if (response.StatusCode != HttpStatusCode.Created)
            {
                throw new InvalidOperationException($"新增用户失败：{await response.Content.ReadAsStringAsync(cancellationToken)}");
            }
        }

        CapacitySeedDuration = TimeProvider.System.GetElapsedTime(started);
    }

    public async ValueTask DisposeAsync()
    {
        if (Results.Count > 0)
        {
            await File.WriteAllTextAsync(PerfSettings.ReportPath, PerfReport.Render(Results, SeedDuration));
        }

        if (CapacityResults.Count > 0)
        {
            await File.WriteAllTextAsync(Path.ChangeExtension(PerfSettings.ReportPath, null) + "-capacity.md", PerfReport.RenderCapacity(CapacityResults, CapacitySeedDuration));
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
