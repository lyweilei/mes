using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Performance.Tests;

/// <summary>
/// 用 COPY 批量写入物料（走 API 逐条新增 10 万行要数十分钟）。数据确定（固定随机种子），各次运行可比。
/// PostgreSQL 不允许受 RLS 约束的角色执行 COPY FROM，所以以超级用户连接写入（只在测试准备中），显式写 tenant_id；
/// 查询仍经应用角色、受 RLS 约束。
/// </summary>
internal static class MaterialSeeder
{
    /// <summary>自定义字段：键为字段编码；类型覆盖契约里可筛选的主要类型，另有不参与筛选的长文本撑大 ext。</summary>
    public static readonly object[] CustomFields =
    [
        new { code = "customer_part_no", type = "text", name = "客户料号", filterable = true },
        new { code = "spec", type = "text", name = "规格型号", filterable = true },
        new { code = "grade", type = "select", name = "等级", filterable = true, options = Options("a", "b", "c", "d", "e") },
        new { code = "colors", type = "multiSelect", name = "颜色", filterable = true, options = Options("red", "blue", "green", "black", "white") },
        new { code = "qty", type = "integer", name = "最小包装数", filterable = true },
        new { code = "price", type = "decimal", name = "参考单价", filterable = true, scale = 3 },
        new { code = "supply_date", type = "date", name = "首次供货日期", filterable = true },
        new { code = "key_part", type = "switch", name = "关键件", filterable = true },
        new { code = "supplier", type = "text", name = "默认供应商" },
        new { code = "remark", type = "textarea", name = "备注", listVisible = false },
    ];

    private static readonly string[] _materials = ["钢", "铝", "铜", "不锈钢", "塑料", "橡胶"];
    private static readonly string[] _parts = ["底板", "侧板", "支架", "螺栓", "垫片", "轴套", "法兰", "外壳", "齿轮", "弹簧"];
    private static readonly string[] _types = ["self_made", "purchased", "outsourced", "phantom"];
    private static readonly string[] _units = ["个", "件", "套", "kg", "m"];
    private static readonly string[] _grades = ["a", "b", "c", "d", "e"];
    private static readonly string[] _colors = ["red", "blue", "green", "black", "white"];
    private static readonly string[] _suppliers = ["华东精密", "联创五金", "恒通塑胶", "宏达铸造", "新锐机电"];

    public static async Task SeedAsync(string superuserConnectionString, Guid tenantId, int rows, int seed, CancellationToken cancellationToken)
    {
        var random = new Random(seed);
        var userId = Guid.CreateVersion7();
        var now = TimeProvider.System.GetUtcNow();

        await using var connection = new NpgsqlConnection(superuserConnectionString);
        await connection.OpenAsync(cancellationToken);
        var unitIds = new Guid[_units.Length];
        for (var u = 0; u < _units.Length; u++)
        {
            unitIds[u] = Guid.CreateVersion7();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO basedata.unit (id, tenant_id, code, name, scale, rounding, status, ext, created_at, updated_at) VALUES (@id, @tenant, @code, @name, 0, 'half_up', 'active', '{}'::jsonb, @now, @now)",
                connection);
            insert.Parameters.AddWithValue("id", unitIds[u]);
            insert.Parameters.AddWithValue("tenant", tenantId);
            insert.Parameters.AddWithValue("code", "U" + u.ToString(CultureInfo.InvariantCulture));
            insert.Parameters.AddWithValue("name", _units[u]);
            insert.Parameters.AddWithValue("now", now);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY basedata.material (id, tenant_id, code, name, material_type, uom_id, status, ext, created_at, created_by, updated_at, updated_by) FROM STDIN (FORMAT BINARY)",
            cancellationToken))
        {
            for (var i = 1; i <= rows; i++)
            {
                await writer.StartRowAsync(cancellationToken);
                await writer.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"M-{i:D6}"), NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(Pick(random, _materials) + Pick(random, _parts) + random.Next(1, 100).ToString(CultureInfo.InvariantCulture), NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(Pick(random, _types), NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(unitIds[random.Next(unitIds.Length)], NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync("active", NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(Ext(random).ToJsonString(), NpgsqlDbType.Jsonb, cancellationToken);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                await writer.WriteAsync(userId, NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                await writer.WriteAsync(userId, NpgsqlDbType.Uuid, cancellationToken);
            }

            await writer.CompleteAsync(cancellationToken);
        }
    }

    /// <summary>更新统计信息，让查询计划基于真实分布（生产库由 autovacuum 完成）。</summary>
    public static async Task AnalyzeAsync(string superuserConnectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(superuserConnectionString);
        await connection.OpenAsync(cancellationToken);
        // 容器的 /dev/shm 只有 64 MB，百万行时并行清理会申请不到共享内存；VACUUM 不能与其他语句合批，分两条执行
        foreach (var sql in new[] { "SET max_parallel_maintenance_workers = 0", "VACUUM ANALYZE basedata.material" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>值的形态与经 API 保存的一致（小数为字符串、日期 YYYY-MM-DD）；约一成的行不填客户料号与颜色，模拟空值。</summary>
    private static JsonObject Ext(Random random)
    {
        var ext = new JsonObject
        {
            // 约 8000 种取值，每个值命中十几行：等于类筛选有结果可数
            ["spec"] = string.Create(CultureInfo.InvariantCulture, $"{random.Next(10, 100)}x{random.Next(10, 100)}"),
            ["grade"] = Pick(random, _grades),
            ["qty"] = random.Next(1, 10_001),
            ["price"] = (random.Next(0, 1_000_000) / 1000m).ToString("0.000", CultureInfo.InvariantCulture),
            ["supply_date"] = new DateOnly(2025, 1, 1).AddDays(random.Next(0, 3 * 365)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["key_part"] = random.Next(5) == 0,
            ["supplier"] = Pick(random, _suppliers),
            ["remark"] = "常规件，按标准包装入库；来料检验按抽检方案执行，异常时通知质量部。批次" + random.Next(1000, 9999).ToString(CultureInfo.InvariantCulture),
        };

        if (random.Next(10) > 0)
        {
            ext["customer_part_no"] = string.Create(CultureInfo.InvariantCulture, $"CP-{random.Next(0, 1_000_000):D6}");
            ext["colors"] = new JsonArray([.. _colors.Where(_ => random.Next(3) == 0).Select(color => (JsonNode)JsonValue.Create(color))]);
        }

        return ext;
    }

    private static string Pick(Random random, string[] values) => values[random.Next(values.Length)];

    private static object[] Options(params string[] values) => [.. values.Select(value => new { value, label = value })];
}
