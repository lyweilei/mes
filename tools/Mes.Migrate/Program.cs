using Platform.Kernel.Data.Migrations;

namespace Mes.Migrate;

/// <summary>
/// 用法：<c>dotnet run --project tools/Mes.Migrate -- [--dir &lt;脚本目录&gt;] [--connection &lt;erp_owner 连接串&gt;]</c>。
/// 连接串缺省取环境变量 <c>ConnectionStrings__Migrations</c>，目录缺省为仓库内的 <c>deploy/postgres/migrations</c>。
/// </summary>
internal static class Program
{
    private const string ConnectionEnvironmentVariable = "ConnectionStrings__Migrations";

    private static async Task<int> Main(string[] args)
    {
        string? directory = null;
        string? connection = Environment.GetEnvironmentVariable(ConnectionEnvironmentVariable);
        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--dir" when value is not null:
                    directory = value;
                    i++;
                    break;
                case "--connection" when value is not null:
                    connection = value;
                    i++;
                    break;
                default:
                    Console.Error.WriteLine("用法：Mes.Migrate [--dir <脚本目录>] [--connection <erp_owner 连接串，缺省取 ConnectionStrings__Migrations>]");
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(connection))
        {
            Console.Error.WriteLine($"缺少 erp_owner 连接串：用 --connection 或环境变量 {ConnectionEnvironmentVariable}");
            return 2;
        }

        try
        {
            var scripts = SqlMigrationScript.LoadFrom(directory ?? FindDefaultDirectory());
            using var cancellation = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            var applied = await new SqlMigrationRunner(connection).ApplyPendingAsync(scripts, cancellation.Token, Console.WriteLine);
            Console.WriteLine(applied.Count == 0 ? $"无待执行迁移（共 {scripts.Count} 个脚本）" : $"完成：执行 {applied.Count} 个迁移");
            return 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or DirectoryNotFoundException or Npgsql.NpgsqlException)
        {
            Console.Error.WriteLine($"迁移失败：{exception.Message}");
            return 1;
        }
    }

    private static string FindDefaultDirectory()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "deploy", "postgres", "migrations");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("找不到 deploy/postgres/migrations，请用 --dir 指定");
    }
}
