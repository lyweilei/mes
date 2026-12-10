using Npgsql;
using Platform.Kernel.Data;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests.Rls;

/// <summary>
/// QA-002 结构审计：宿主装配的全部租户 schema（内核 + 每个业务模块）中的每张表，RLS 配置都必须与内核生成的完全一致；
/// 新模块的表自动纳入。另审计数据库角色，以及视图、SECURITY DEFINER 函数这类能绕过 RLS 的对象。
/// </summary>
public class RlsAuditTests(IsolationHostFixture fixture)
{
    /// <summary>EF 迁移历史表不含租户数据，不要求 RLS。</summary>
    private const string MigrationsHistoryTable = "__ef_migrations_history";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TenantSchemas_AreAuditedAndNotEmpty()
    {
        // 防止审计因为查不到表而形同虚设
        fixture.TenantSchemas.ShouldContain("kernel");
        fixture.TenantSchemas.ShouldContain("basedata");
        (await LoadTablesAsync()).ShouldContain(table => table.Name == RlsSql.ProbeTable);
    }

    [Fact]
    public async Task EveryTenantTable_HasForcedRowLevelSecurity()
    {
        var violations = (await LoadTablesAsync())
            .Where(table => table.IsTenantTable && !(table.RowSecurity && table.ForceRowSecurity))
            .Select(table => table.Name)
            .ToList();

        violations.ShouldBeEmpty("租户表必须 ENABLE 并 FORCE ROW LEVEL SECURITY（docs/standards/06 §7）");
    }

    [Fact]
    public async Task EveryTenantTable_HasNonNullUuidTenantColumn()
    {
        var violations = (await LoadTablesAsync())
            .Where(table => table.IsTenantTable && table.TenantColumn != "uuid NOT NULL")
            .Select(table => $"{table.Name}：{table.TenantColumn ?? "缺少 tenant_id"}")
            .ToList();

        violations.ShouldBeEmpty("租户表必须有 tenant_id uuid NOT NULL（docs/standards/06 §5）");
    }

    [Fact]
    public async Task EveryTable_IsOwnedByMigrationRole()
    {
        // 应用角色若是属主，默认绕过 RLS（方案 §3.3 第三条）
        var violations = (await LoadTablesAsync())
            .Where(table => table.Owner != "erp_owner")
            .Select(table => $"{table.Name}：{table.Owner}")
            .ToList();

        violations.ShouldBeEmpty("租户 schema 中的表必须归 erp_owner 所有");
    }

    [Fact]
    public async Task EveryTenantTable_HasExactlyTheKernelPolicy()
    {
        // 多一条宽松（PERMISSIVE）策略就会与 tenant_isolation 取「或」，等于开了后门
        var expected = await LoadReferencePolicyAsync();
        var violations = new List<string>();

        foreach (var table in (await LoadTablesAsync()).Where(table => table.IsTenantTable))
        {
            if (table.Policies.Count != 1)
            {
                violations.Add($"{table.Name}：应只有一条策略，实际 {table.Policies.Count} 条（{string.Join("、", table.Policies.Select(policy => policy.Name))}）");
                continue;
            }

            var actual = table.Policies[0];
            if (actual != expected with { Name = RowLevelSecurity.PolicyName })
            {
                violations.Add($"{table.Name}：{actual} 与内核生成的 {expected} 不一致");
            }
        }

        violations.ShouldBeEmpty("租户表的 RLS 策略必须由内核迁移生成器生成，不得手改（docs/standards/06 §7）");
    }

    [Fact]
    public async Task TenantSchemas_HaveNoViewsBypassingRowLevelSecurity()
    {
        // 视图默认以属主身份访问底表，属主受 FORCE 约束但物化视图根本不支持 RLS；普通视图必须 security_invoker
        var violations = await ListAsync(
            """
            SELECT n.nspname || '.' || c.relname || '（' || c.relkind::text || '）'
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = ANY(@schemas)
              AND (c.relkind = 'm' OR (c.relkind = 'v' AND NOT coalesce('security_invoker=true' = ANY(c.reloptions), false)))
            """);

        violations.ShouldBeEmpty("租户 schema 中禁止物化视图；视图必须 WITH (security_invoker = true)");
    }

    [Fact]
    public async Task TenantSchemas_HaveNoSecurityDefinerFunctions()
    {
        var violations = await ListAsync(
            """
            SELECT n.nspname || '.' || p.proname
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = ANY(@schemas) AND p.prosecdef
            """);

        violations.ShouldBeEmpty("租户 schema 中禁止 SECURITY DEFINER 函数：它以定义者身份执行，可能绕过 RLS");
    }

    [Theory]
    [InlineData("erp_owner", false)]
    [InlineData("erp_app", false)]
    [InlineData("erp_readonly", false)]
    [InlineData("erp_platform", true)]
    public async Task DatabaseRoles_BypassRowLevelSecurityOnlyForPlatform(string role, bool bypassRls)
    {
        await using var connection = await OpenPlatformConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT rolbypassrls, rolsuper FROM pg_roles WHERE rolname = @role", connection);
        command.Parameters.AddWithValue("role", role);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);

        (await reader.ReadAsync(CancellationToken)).ShouldBeTrue($"角色 {role} 不存在");
        reader.GetBoolean(0).ShouldBe(bypassRls, $"{role} 的 BYPASSRLS");
        reader.GetBoolean(1).ShouldBeFalse($"{role} 不得是超级用户");
    }

    [Theory]
    [InlineData("erp_app")]
    [InlineData("erp_readonly")]
    public async Task RlsBoundRoles_CannotCreateObjectsInTenantSchemas(string role)
    {
        // 能建表就能成为属主，从而绕过 RLS
        var violations = await ListAsync(
            "SELECT s FROM unnest(@schemas) AS s WHERE has_schema_privilege(@role, s, 'CREATE')", ("role", role));

        violations.ShouldBeEmpty($"{role} 不得在租户 schema 中建对象");
    }

    [Theory]
    [InlineData("erp_app")]
    public async Task AppRole_HasNoAccessToPlatformSchema(string role)
    {
        await using var connection = await OpenPlatformConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT has_schema_privilege(@role, 'platform', 'USAGE')", connection);
        command.Parameters.AddWithValue("role", role);

        ((bool)(await command.ExecuteScalarAsync(CancellationToken))!).ShouldBeFalse();
    }

    private async Task<List<TableInfo>> LoadTablesAsync()
    {
        await using var connection = await OpenPlatformConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT n.nspname || '.' || c.relname,
                   c.relrowsecurity, c.relforcerowsecurity, pg_get_userbyid(c.relowner),
                   (SELECT format_type(a.atttypid, a.atttypmod) || CASE WHEN a.attnotnull THEN ' NOT NULL' ELSE '' END
                      FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped),
                   coalesce((SELECT array_agg(p.policyname || '|' || p.permissive || '|' || p.cmd || '|' || array_to_string(p.roles, ',')
                                              || '|' || coalesce(p.qual, '') || '|' || coalesce(p.with_check, '') ORDER BY p.policyname)
                               FROM pg_policies p WHERE p.schemaname = n.nspname AND p.tablename = c.relname), '{}')
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = ANY(@schemas) AND c.relkind IN ('r', 'p')
            ORDER BY 1
            """,
            connection);
        command.Parameters.AddWithValue("schemas", fixture.TenantSchemas.ToArray());

        var tables = new List<TableInfo>();
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        while (await reader.ReadAsync(CancellationToken))
        {
            var name = reader.GetString(0);
            tables.Add(new TableInfo(
                name,
                IsTenantTable: !name.EndsWith("." + MigrationsHistoryTable, StringComparison.Ordinal),
                RowSecurity: reader.GetBoolean(1),
                ForceRowSecurity: reader.GetBoolean(2),
                Owner: reader.GetString(3),
                TenantColumn: reader.IsDBNull(4) ? null : reader.GetString(4),
                Policies: [.. reader.GetFieldValue<string[]>(5).Select(PolicyInfo.Parse)]));
        }

        return tables;
    }

    /// <summary>
    /// 用内核的 <see cref="RowLevelSecurity"/> 语句在临时表上建一条策略，读出数据库规范化后的文本作为基准，
    /// 不在测试里硬编码 PostgreSQL 的反解析格式。
    /// </summary>
    private async Task<PolicyInfo> LoadReferencePolicyAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.Database.SuperuserConnectionString);
        await connection.OpenAsync(CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);

        await RlsSql.ExecuteAsync(connection, transaction, "CREATE TEMP TABLE rls_reference (tenant_id uuid NOT NULL) ON COMMIT DROP");
        foreach (var statement in RowLevelSecurity.EnableStatements("pg_temp.rls_reference"))
        {
            await RlsSql.ExecuteAsync(connection, transaction, statement);
        }

        var policies = await RlsSql.ListAsync<string>(
            connection,
            transaction,
            """
            SELECT p.policyname || '|' || p.permissive || '|' || p.cmd || '|' || array_to_string(p.roles, ',')
                   || '|' || coalesce(p.qual, '') || '|' || coalesce(p.with_check, '')
            FROM pg_policies p WHERE p.tablename = 'rls_reference' AND p.schemaname LIKE 'pg_temp%'
            """);

        await transaction.RollbackAsync(CancellationToken);
        return PolicyInfo.Parse(policies.ShouldHaveSingleItem());
    }

    private async Task<List<string>> ListAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await OpenPlatformConnectionAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("schemas", fixture.TenantSchemas.ToArray());
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        while (await reader.ReadAsync(CancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private async Task<NpgsqlConnection> OpenPlatformConnectionAsync()
    {
        var connection = new NpgsqlConnection(fixture.Database.PlatformConnectionString);
        await connection.OpenAsync(CancellationToken);
        return connection;
    }

    private sealed record TableInfo(
        string Name, bool IsTenantTable, bool RowSecurity, bool ForceRowSecurity, string Owner, string? TenantColumn, IReadOnlyList<PolicyInfo> Policies);

    private sealed record PolicyInfo(string Name, string Permissive, string Command, string Roles, string Using, string WithCheck)
    {
        public static PolicyInfo Parse(string text)
        {
            var parts = text.Split('|');
            parts.Length.ShouldBe(6, $"无法解析策略：{text}");
            return new PolicyInfo(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]);
        }

        public override string ToString() => $"{Name} {Permissive} {Command} TO {Roles} USING {Using} WITH CHECK {WithCheck}";
    }
}
