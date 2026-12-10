using Npgsql;
using NpgsqlTypes;

namespace TenantIsolation.Tests.Rls;

/// <summary>QA-002 的纯 SQL 辅助：不经过 EF 与内核拦截器，直接验证数据库这一层防护本身。</summary>
internal static class RlsSql
{
    public const string ProbeTable = "probe.probe_item";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    /// <summary>与内核事务拦截器相同的写法：事务级设置租户变量。</summary>
    public static Task SetTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid tenantId) =>
        ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id, true)", ("tenant_id", tenantId.ToString()));

    public static async Task<int> ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = CreateCommand(connection, transaction, sql, parameters);
        return await command.ExecuteNonQueryAsync(CancellationToken);
    }

    public static async Task<T> ScalarAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = CreateCommand(connection, transaction, sql, parameters);
        return (T)(await command.ExecuteScalarAsync(CancellationToken))!;
    }

    public static async Task<List<T>> ListAsync<T>(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = CreateCommand(connection, transaction, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(CancellationToken);
        var result = new List<T>();
        while (await reader.ReadAsync(CancellationToken))
        {
            result.Add(reader.GetFieldValue<T>(0));
        }

        return result;
    }

    /// <summary>以平台角色（BYPASSRLS）插入探针数据，绕开被测的策略本身。</summary>
    public static async Task SeedAsync(string platformConnectionString, Guid tenantId, params string[] names)
    {
        await using var connection = new NpgsqlConnection(platformConnectionString);
        await connection.OpenAsync(CancellationToken);
        foreach (var name in names)
        {
            await ExecuteAsync(
                connection,
                null,
                $"INSERT INTO {ProbeTable} (id, tenant_id, name) VALUES (@id, @tenant_id, @name)",
                ("id", Guid.CreateVersion7()),
                ("tenant_id", tenantId),
                ("name", name));
        }
    }

    private static NpgsqlCommand CreateCommand(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.Add(value is string text
                ? new NpgsqlParameter(name, NpgsqlDbType.Text) { Value = text }
                : new NpgsqlParameter(name, value));
        }

        return command;
    }
}
