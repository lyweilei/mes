using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel.Data;
using Platform.Kernel.Metadata;
using TenantIsolation.Tests.Hosting;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests.Metadata;

/// <summary>
/// 元数据内核（BE-008）结构审计：宿主登记的每个可扩展业务对象，其表都有 <c>ext jsonb NOT NULL DEFAULT '{}'</c>
/// 与 GIN 索引 <c>gx_&lt;表&gt;_ext</c>（docs/standards/06 §4 §6）。新模块声明业务对象后自动纳入。
/// </summary>
public class BusinessObjectTableAuditTests(IsolationHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Registry_ContainsProbeObject()
    {
        // 防止审计因为没有业务对象而空跑
        fixture.Services.GetRequiredService<IBusinessObjectRegistry>().Find(ProbeModule.ItemObjectCode).ShouldNotBeNull();
    }

    [Fact]
    public async Task EveryBusinessObjectTable_HasJsonbExtColumnWithGinIndex()
    {
        var registry = fixture.Services.GetRequiredService<IBusinessObjectRegistry>();
        await using var connection = new NpgsqlConnection(fixture.Database.OwnerConnectionString);
        await connection.OpenAsync(CancellationToken);

        var violations = new List<string>();
        foreach (var businessObject in registry.All)
        {
            var parts = businessObject.TableName.Split('.');
            var (schema, table) = (parts[0], parts[1]);

            await using (var column = new NpgsqlCommand(
                """
                SELECT format_type(a.atttypid, a.atttypmod) || CASE WHEN a.attnotnull THEN ' NOT NULL' ELSE '' END
                       || coalesce(' DEFAULT ' || pg_get_expr(d.adbin, d.adrelid), '')
                FROM pg_attribute a
                JOIN pg_class c ON c.oid = a.attrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
                WHERE n.nspname = @schema AND c.relname = @table AND a.attname = 'ext' AND NOT a.attisdropped
                """,
                connection))
            {
                column.Parameters.AddWithValue("schema", schema);
                column.Parameters.AddWithValue("table", table);
                var definition = (string?)await column.ExecuteScalarAsync(CancellationToken);
                if (definition != "jsonb NOT NULL DEFAULT '{}'::jsonb")
                {
                    violations.Add($"{businessObject.Code}（{businessObject.TableName}）的 ext 列：{definition ?? "缺失"}");
                }
            }

            await using var index = new NpgsqlCommand(
                "SELECT indexdef FROM pg_indexes WHERE schemaname = @schema AND tablename = @table AND indexname = @index",
                connection);
            index.Parameters.AddWithValue("schema", schema);
            index.Parameters.AddWithValue("table", table);
            index.Parameters.AddWithValue("index", $"gx_{table}_ext");
            var indexDefinition = (string?)await index.ExecuteScalarAsync(CancellationToken);
            if (indexDefinition is null || !indexDefinition.Contains("USING gin (ext)", StringComparison.Ordinal))
            {
                violations.Add($"{businessObject.Code}（{businessObject.TableName}）缺少 GIN 索引 gx_{table}_ext：{indexDefinition ?? "无"}");
            }
        }

        violations.ShouldBeEmpty("业务对象的实体要实现 BuildingBlocks.Metadata.IExtensible（ADR 0009）");
    }

    [Fact]
    public async Task EveryBusinessObjectTable_HasIdAndSystemFieldColumns()
    {
        // 动态列表（BE-010，ADR 0015）按「预置字段键的蛇形 = 列名」查询，主键列为 id
        var registry = fixture.Services.GetRequiredService<IBusinessObjectRegistry>();
        await using var connection = new NpgsqlConnection(fixture.Database.OwnerConnectionString);
        await connection.OpenAsync(CancellationToken);

        var violations = new List<string>();
        foreach (var businessObject in registry.All)
        {
            var parts = businessObject.TableName.Split('.');
            await using var command = new NpgsqlCommand(
                "SELECT column_name FROM information_schema.columns WHERE table_schema = @schema AND table_name = @table",
                connection);
            command.Parameters.AddWithValue("schema", parts[0]);
            command.Parameters.AddWithValue("table", parts[1]);
            var columns = new HashSet<string>(StringComparer.Ordinal);
            await using (var reader = await command.ExecuteReaderAsync(CancellationToken))
            {
                while (await reader.ReadAsync(CancellationToken))
                {
                    columns.Add(reader.GetString(0));
                }
            }

            foreach (var column in businessObject.SystemFields.Select(field => SnakeCase.Convert(field.Key)).Prepend("id"))
            {
                if (!columns.Contains(column))
                {
                    violations.Add($"{businessObject.Code}（{businessObject.TableName}）缺少列 {column}");
                }
            }
        }

        violations.ShouldBeEmpty("预置字段键必须与实体属性同名（列名为其蛇形）");
    }
}
