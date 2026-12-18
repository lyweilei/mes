using Npgsql;

namespace Platform.Kernel.Data.Migrations;

/// <summary>
/// 迁移执行器（ADR 0088）：以 <c>erp_owner</c> 按编号顺序执行尚未执行的 SQL 脚本，历史记在 <c>public.sql_migration_history</c>。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>每个脚本在一个事务内执行，失败回滚并停止，后续脚本不执行；</item>
/// <item>会话级咨询锁保证多个实例同时启动时只有一个在执行；</item>
/// <item>已执行脚本的校验和与文件不符（被改动）时拒绝继续；历史里有而目录里没有的脚本同样拒绝（部署包不完整）；</item>
/// <item><see cref="BaselineAsync"/>：全新建库（表由模型脚本一次建成，已是最新结构）时把现有脚本记为已执行而不执行。</item>
/// </list>
/// </remarks>
public sealed class SqlMigrationRunner(string ownerConnectionString)
{
    private const long LockKey = 0x4d45_535f_4d49_4752; // "MES_MIGR"

    /// <summary>执行全部待执行脚本，返回本次执行的编号（按序）。</summary>
    public async Task<IReadOnlyList<string>> ApplyPendingAsync(
        IReadOnlyList<SqlMigrationScript> scripts, CancellationToken cancellationToken, Action<string>? log = null)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await LockAsync(connection, cancellationToken);
        try
        {
            var history = await ReadHistoryAsync(connection, scripts, cancellationToken);
            var applied = new List<string>();
            foreach (var script in scripts.Where(script => !history.ContainsKey(script.Id)))
            {
                log?.Invoke($"执行 {script.Id}");
                await RunInTransactionAsync(connection, script, baselined: false, cancellationToken);
                applied.Add(script.Id);
            }

            return applied;
        }
        finally
        {
            await UnlockAsync(connection);
        }
    }

    /// <summary>把尚未记录的脚本记为已执行（不执行），返回被记录的编号。仅用于刚由模型脚本建出的新库。</summary>
    public async Task<IReadOnlyList<string>> BaselineAsync(IReadOnlyList<SqlMigrationScript> scripts, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await LockAsync(connection, cancellationToken);
        try
        {
            var history = await ReadHistoryAsync(connection, scripts, cancellationToken);
            var recorded = new List<string>();
            foreach (var script in scripts.Where(script => !history.ContainsKey(script.Id)))
            {
                await RunInTransactionAsync(connection, script, baselined: true, cancellationToken);
                recorded.Add(script.Id);
            }

            return recorded;
        }
        finally
        {
            await UnlockAsync(connection);
        }
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task LockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock({LockKey})", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task UnlockAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand($"SELECT pg_advisory_unlock({LockKey})", connection);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private static async Task<Dictionary<string, string>> ReadHistoryAsync(
        NpgsqlConnection connection, IReadOnlyList<SqlMigrationScript> scripts, CancellationToken cancellationToken)
    {
        await using (var create = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS public.sql_migration_history (
                id text PRIMARY KEY,
                checksum text NOT NULL,
                baselined boolean NOT NULL DEFAULT false,
                applied_at timestamptz NOT NULL DEFAULT now()
            )
            """, connection))
        {
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var history = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var select = new NpgsqlCommand("SELECT id, checksum FROM public.sql_migration_history", connection))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                history[reader.GetString(0)] = reader.GetString(1);
            }
        }

        var byId = scripts.ToDictionary(script => script.Id, StringComparer.Ordinal);
        foreach (var (id, checksum) in history)
        {
            if (!byId.TryGetValue(id, out var script))
            {
                throw new InvalidOperationException($"迁移 {id} 已执行过，但脚本目录里没有它：部署包不完整或版本回退，已停止");
            }

            if (script.Checksum != checksum)
            {
                throw new InvalidOperationException($"迁移 {id} 已执行过，但脚本内容被改动（校验和不符）：已执行的脚本不可修改，请新增脚本");
            }
        }

        return history;
    }

    private static async Task RunInTransactionAsync(
        NpgsqlConnection connection, SqlMigrationScript script, bool baselined, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!baselined)
        {
            await using var run = new NpgsqlCommand(script.Sql, connection, transaction);
            await run.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var record = new NpgsqlCommand(
            "INSERT INTO public.sql_migration_history (id, checksum, baselined) VALUES (@id, @checksum, @baselined)", connection, transaction))
        {
            record.Parameters.AddWithValue("id", script.Id);
            record.Parameters.AddWithValue("checksum", script.Checksum);
            record.Parameters.AddWithValue("baselined", baselined);
            await record.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
