using Npgsql;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests.Rls;

/// <summary>
/// QA-002 RLS 专项：被标为 LEAKPROOF 的内置函数（ADR 0022）。LEAKPROOF 允许计划器先于 RLS 策略对其他租户的行求值，
/// 因而名单必须经过安全评审、不得悄悄扩大；标记之后 RLS 依然只返回本租户的行，且自定义字段筛选确实用上了 GIN 索引。
/// </summary>
public class RlsLeakproofTests(IsolationHostFixture fixture)
{
    /// <summary>经过安全评审、在业务库中标为 LEAKPROOF 的内置函数（<c>deploy/postgres/init/02-leakproof-functions.sh</c>）。</summary>
    private static readonly string[] _reviewedLeakproofFunctions = ["jsonb_contains(jsonb,jsonb)"];

    private const string Table = "basedata.material";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LeakproofFunctions_AreOnlyTheReviewedOnes()
    {
        // 与同一集群中未改动过的 postgres 库对比：多出来的就是初始化脚本标记的
        const string Sql = "SELECT p.oid::regprocedure::text FROM pg_proc p WHERE p.proleakproof ORDER BY 1";
        var stock = await ListAsync(new NpgsqlConnectionStringBuilder(fixture.Database.SuperuserConnectionString) { Database = "postgres" }.ConnectionString, Sql);
        var business = await ListAsync(fixture.Database.SuperuserConnectionString, Sql);

        business.Except(stock).Order(StringComparer.Ordinal).ToArray().ShouldBe(
            _reviewedLeakproofFunctions,
            customMessage: "业务库中被标为 LEAKPROOF 的函数必须正好是经过安全评审的名单（ADR 0022）；新增须先评审并更新本名单");
        stock.Except(business).ShouldBeEmpty("业务库不应撤销内置函数的 LEAKPROOF 标记");
    }

    [Fact]
    public async Task JsonbContainment_UnderRls_UsesGinIndexAndReturnsOnlyOwnRows()
    {
        var tenantA = Guid.CreateVersion7();
        var tenantB = Guid.CreateVersion7();
        var marker = "leakproof-" + Guid.CreateVersion7().ToString("N");
        await SeedMaterialsAsync(tenantA, "a", marker, hits: 1);
        await SeedMaterialsAsync(tenantB, "b", marker, hits: 5);

        await using var connection = new NpgsqlConnection(fixture.Database.AppConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await RlsSql.SetTenantAsync(connection, transaction, tenantA);

        // 数据量小时计划器本就倾向顺序扫描；关掉它，看 GIN 是否「能」被选为索引条件（非 LEAKPROOF 时只能退回租户索引 + 过滤）
        await RlsSql.ExecuteAsync(connection, transaction, "SET LOCAL enable_seqscan = off");
        var single = $"SELECT name FROM {Table} WHERE ext @> jsonb_build_object('spec', @marker::text)";
        var any = $"SELECT name FROM {Table} WHERE ext @> ANY(ARRAY[jsonb_build_object('spec', @marker::text), '{{\"spec\":\"none\"}}'::jsonb])";

        foreach (var sql in new[] { single, any })
        {
            var plan = string.Join('\n', await RlsSql.ListAsync<string>(connection, transaction, "EXPLAIN " + sql, ("marker", marker)));
            plan.ShouldContain("Bitmap Index Scan on gx_material_ext", customMessage: plan);
            plan.ShouldContain("Index Cond: (ext @>", customMessage: plan);

            (await RlsSql.ListAsync<string>(connection, transaction, sql, ("marker", marker))).ShouldBe(["a"]);
        }
    }

    /// <summary>
    /// 以平台角色（BYPASSRLS）写入一个租户的物料：3000 行普通数据 + <paramref name="hits"/> 行规格为标记值的；名称统一为 <paramref name="name"/>，用来分辨行属于哪个租户。
    /// </summary>
    private async Task SeedMaterialsAsync(Guid tenantId, string name, string marker, int hits)
    {
        await using var connection = new NpgsqlConnection(fixture.Database.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        await RlsSql.ExecuteAsync(
            connection,
            null,
            $"""
             WITH unit AS (
                 INSERT INTO basedata.unit (id, tenant_id, code, name, scale, rounding, status, ext, created_at, updated_at)
                 VALUES (gen_random_uuid(), @tenant_id, 'U', 'u', 0, 'half_up', 'active', jsonb_build_object(), now(), now())
                 RETURNING id
             )
             INSERT INTO {Table} (id, tenant_id, code, name, material_type, uom_id, status, ext, created_at, created_by, updated_at, updated_by)
             SELECT gen_random_uuid(), @tenant_id,
                    @marker || '-' || i, @name, 'self_made', unit.id, 'draft',
                    jsonb_build_object('spec', CASE WHEN i <= @hits THEN @marker ELSE 's' || i END),
                    now(), @tenant_id, now(), @tenant_id
             FROM generate_series(1, 3000 + @hits) AS i, unit
             """,
            ("tenant_id", tenantId),
            ("name", name),
            ("marker", marker),
            ("hits", hits));

        // ANALYZE 只能由属主或超级用户执行
        await using var superuser = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await superuser.OpenAsync(CancellationToken);
        await RlsSql.ExecuteAsync(superuser, null, $"ANALYZE {Table}");
    }

    private static async Task<List<string>> ListAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(CancellationToken);
        return await RlsSql.ListAsync<string>(connection, null, sql);
    }
}
