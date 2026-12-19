using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace Performance.Tests;

/// <summary>
/// NF-10 容量基线的 BOM 造数：用 COPY 写入 <c>headers</c> 个已生效 BOM，每个 <c>linesPer</c> 行明细（默认 1 万 × 100 = 100 万行）。
/// 父件取编码最小的 <c>headers</c> 个物料，子件取编码更大的物料（保证不成环，多层展开可用）。
/// </summary>
internal static class BomSeeder
{
    public static async Task SeedAsync(string superuserConnectionString, Guid tenantId, int headers, int linesPer, int seed, CancellationToken cancellationToken)
    {
        var random = new Random(seed);
        var userId = Guid.CreateVersion7();
        var now = TimeProvider.System.GetUtcNow();

        await using var connection = new NpgsqlConnection(superuserConnectionString + ";Command Timeout=900");
        await connection.OpenAsync(cancellationToken);

        var materials = new List<Guid>();
        await using (var query = new NpgsqlCommand("SELECT id FROM basedata.material WHERE tenant_id = @tenant ORDER BY code", connection))
        {
            query.Parameters.AddWithValue("tenant", tenantId);
            await using var reader = await query.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                materials.Add(reader.GetGuid(0));
            }
        }

        if (materials.Count < headers + linesPer + 1)
        {
            throw new InvalidOperationException($"物料只有 {materials.Count} 行，不够造 {headers} 个 BOM（每个 {linesPer} 行明细）。");
        }

        var bomIds = new Guid[headers];
        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY basedata.bom (id, tenant_id, code, parent_material_id, version_no, effective_date, status, remark, source_bom_id, ext, created_at, created_by, updated_at, updated_by) FROM STDIN (FORMAT BINARY)",
            cancellationToken))
        {
            for (var i = 0; i < headers; i++)
            {
                bomIds[i] = Guid.CreateVersion7();
                await writer.StartRowAsync(cancellationToken);
                await writer.WriteAsync(bomIds[i], NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(string.Create(CultureInfo.InvariantCulture, $"BOM-{i + 1:D6}"), NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(materials[i], NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync("V1", NpgsqlDbType.Text, cancellationToken);
                await writer.WriteAsync(new DateOnly(2026, 1, 1), NpgsqlDbType.Date, cancellationToken);
                await writer.WriteAsync("active", NpgsqlDbType.Text, cancellationToken);
                await writer.WriteNullAsync(cancellationToken);
                await writer.WriteNullAsync(cancellationToken);
                await writer.WriteAsync(new JsonObject().ToJsonString(), NpgsqlDbType.Jsonb, cancellationToken);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                await writer.WriteAsync(userId, NpgsqlDbType.Uuid, cancellationToken);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz, cancellationToken);
                await writer.WriteAsync(userId, NpgsqlDbType.Uuid, cancellationToken);
            }

            await writer.CompleteAsync(cancellationToken);
        }

        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY basedata.bom_line (id, tenant_id, bom_id, line_no, child_material_id, qty, loss_rate, is_key_part, remark, ext) FROM STDIN (FORMAT BINARY)",
            cancellationToken))
        {
            for (var i = 0; i < headers; i++)
            {
                var children = new HashSet<int>();
                while (children.Count < linesPer)
                {
                    children.Add(random.Next(i + 1, materials.Count));
                }

                var lineNo = 0;
                foreach (var child in children)
                {
                    lineNo++;
                    await writer.StartRowAsync(cancellationToken);
                    await writer.WriteAsync(Guid.CreateVersion7(), NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(tenantId, NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(bomIds[i], NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(lineNo, NpgsqlDbType.Integer, cancellationToken);
                    await writer.WriteAsync(materials[child], NpgsqlDbType.Uuid, cancellationToken);
                    await writer.WriteAsync(random.Next(1, 50) / 4m, NpgsqlDbType.Numeric, cancellationToken);
                    await writer.WriteAsync(random.Next(0, 10) * 1m, NpgsqlDbType.Numeric, cancellationToken);
                    await writer.WriteAsync(random.Next(10) == 0, NpgsqlDbType.Boolean, cancellationToken);
                    await writer.WriteNullAsync(cancellationToken);
                    await writer.WriteAsync(new JsonObject().ToJsonString(), NpgsqlDbType.Jsonb, cancellationToken);
                }
            }

            await writer.CompleteAsync(cancellationToken);
        }

        foreach (var sql in new[] { "SET max_parallel_maintenance_workers = 0", "VACUUM ANALYZE basedata.bom", "VACUUM ANALYZE basedata.bom_line" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>编码最小的 <paramref name="count"/> 个物料的 ID（BOM 的父件），用于挑选被测 BOM。</summary>
    public static async Task<IReadOnlyList<Guid>> ParentIdsAsync(string superuserConnectionString, Guid tenantId, int count, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(superuserConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var query = new NpgsqlCommand("SELECT id FROM basedata.bom WHERE tenant_id = @tenant ORDER BY code LIMIT @count", connection);
        query.Parameters.AddWithValue("tenant", tenantId);
        query.Parameters.AddWithValue("count", count);
        var ids = new List<Guid>();
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }
}
