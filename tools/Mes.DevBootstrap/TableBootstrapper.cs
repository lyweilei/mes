using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Kernel;
using Platform.Kernel.Data;

namespace Mes.DevBootstrap;

/// <summary>
/// 以 <c>erp_owner</c>（表属主，默认权限自动授予应用角色）执行各 DbContext 的 <c>GenerateCreateScript()</c>。
/// 全新库建表后由 <c>Program</c> 把现有迁移脚本记为已执行，已有库则执行待执行迁移（ADR 0088）。
/// </summary>
/// <remarks>
/// 标注 <see cref="PlatformOperationAttribute"/>：要解析 <see cref="SystemDbContext"/> 以生成 <c>platform</c> schema 的建表脚本
/// （只生成脚本，不经它读写数据）。
/// </remarks>
[PlatformOperation]
internal sealed class TableBootstrapper(IServiceProvider services, string ownerConnectionString)
{
    /// <summary>本次是否把全部上下文的表都新建了（即全新的库，结构已是最新，迁移脚本只需记为已执行）。</summary>
    public bool CreatedAll { get; private set; }

    /// <summary>为每个上下文建表。已全部存在则跳过；只存在一部分说明库与模型不一致，报错并提示重建。</summary>
    public async Task<bool> RunAsync(IEnumerable<Type> contextTypes, CancellationToken cancellationToken)
    {
        await using var dataSource = NpgsqlDataSource.Create(ownerConnectionString);
        var succeeded = true;
        var skipped = 0;

        foreach (var contextType in contextTypes)
        {
            string script;
            IReadOnlyList<string> tables;
            await using (var scope = services.CreateAsyncScope())
            {
                var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
                script = context.Database.GenerateCreateScript();

                // 两个上下文可能共用一个 schema（如 kernel），因此按表判断而不是按 schema 判断
                tables = [.. context.Model.GetRelationalModel().Tables
                    .Select(table => $"{table.Schema ?? "public"}.{table.Name}")
                    .Order(StringComparer.Ordinal)];
            }

            var missing = await FindMissingTablesAsync(dataSource, tables, cancellationToken);
            if (missing.Count == 0)
            {
                Console.WriteLine($"  {contextType.Name}: 已存在 {tables.Count} 张表，跳过");
                skipped++;
                continue;
            }

            if (missing.Count < tables.Count)
            {
                Console.Error.WriteLine(
                    $"  {contextType.Name}: 只缺 {missing.Count} / {tables.Count} 张表（{string.Join("、", missing)}），"
                    + "库结构与当前模型不一致。请执行 ./deploy/dev.sh reset 后重新初始化");
                succeeded = false;
                continue;
            }

            // 一个上下文的脚本在一个事务内执行：失败时不留下半套表
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = new NpgsqlCommand(script, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            Console.WriteLine($"  {contextType.Name}: 已建 {tables.Count} 张表（{string.Join("、", tables)}）");
        }

        CreatedAll = succeeded && skipped == 0;
        return succeeded;
    }

    /// <summary>SystemDbContext 在前：platform schema 不依赖其他上下文，便于阅读输出。</summary>
    public static IEnumerable<Type> AllContextTypes(IEnumerable<Type> tenantContextTypes) =>
        [typeof(SystemDbContext), .. tenantContextTypes];

    private static async Task<List<string>> FindMissingTablesAsync(
        NpgsqlDataSource dataSource, IReadOnlyList<string> tables, CancellationToken cancellationToken)
    {
        var missing = new List<string>();
        foreach (var table in tables)
        {
            var parts = table.Split('.', 2);
            await using var command = dataSource.CreateCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_tables WHERE schemaname = $1 AND tablename = $2)");
            command.Parameters.Add(new NpgsqlParameter { Value = parts[0] });
            command.Parameters.Add(new NpgsqlParameter { Value = parts[1] });
            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            {
                missing.Add(table);
            }
        }

        return missing;
    }
}
