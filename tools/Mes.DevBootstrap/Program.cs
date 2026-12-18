using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Data.Migrations;

namespace Mes.DevBootstrap;

/// <summary>本地开发库初始化：建表 + 开发账号。幂等，可重复执行。用法见 deploy/README.md「初始化开发库」。</summary>
/// <remarks>不用顶级语句：顶级语句生成的 <c>Program</c> 会与宿主的 <c>Program</c> 同名冲突。</remarks>
internal static class DevBootstrapProgram
{
    private const string DefaultPhone = "13800138000";
    private const string OwnerConnectionStringName = "Migrations";

    public static async Task<int> Main(string[] args)
    {
        if (!TryParseArguments(args, out var phone, out var tenantId, out var error))
        {
            if (error is not null)
            {
                Console.Error.WriteLine(error);
            }

            PrintUsage();
            return error is null ? 0 : 1;
        }

        // WebApplicationFactory 按此环境变量定位宿主内容根（appsettings*.json 所在目录）
        var repositoryRoot = FindRepositoryRoot();
        Environment.SetEnvironmentVariable("ASPNETCORE_TEST_CONTENTROOT_PLATFORM_HOST", Path.Combine(repositoryRoot, "src", "Platform.Host"));

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        await using var factory = new DevHostFactory();
        var services = factory.Services;
        var ownerConnectionString = services.GetRequiredService<IConfiguration>().GetConnectionString(OwnerConnectionStringName)
            ?? throw new InvalidOperationException($"缺少连接串 ConnectionStrings:{OwnerConnectionStringName}（表属主 erp_owner）。");

        Console.WriteLine("建表（erp_owner）：");
        var tables = new TableBootstrapper(services, ownerConnectionString);
        var tablesReady = await tables.RunAsync(TableBootstrapper.AllContextTypes(factory.TenantDbContextTypes), cancellation.Token);
        if (!tablesReady)
        {
            return 1;
        }

        Console.WriteLine("迁移：");
        var scripts = SqlMigrationScript.LoadFrom(Path.Combine(repositoryRoot, "deploy", "postgres", "migrations"));
        var runner = new SqlMigrationRunner(ownerConnectionString);
        if (tables.CreatedAll)
        {
            // 全新库由模型脚本建成，已是最新结构：现有迁移脚本只记录不执行
            var baselined = await runner.BaselineAsync(scripts, cancellation.Token);
            Console.WriteLine($"  全新库，已把 {baselined.Count} 个迁移记为已执行");
        }
        else
        {
            var applied = await runner.ApplyPendingAsync(scripts, cancellation.Token, message => Console.WriteLine($"  {message}"));
            Console.WriteLine($"  执行 {applied.Count} 个待执行迁移");
        }

        Console.WriteLine("开发账号：");
        if (!await new DevAccountSeeder(services, ownerConnectionString).RunAsync(tenantId, phone, cancellation.Token))
        {
            return 1;
        }

        Console.WriteLine("运营后台账号：");
        if (!await new DevAccountSeeder(services, ownerConnectionString).EnsureOperatorAsync(phone, cancellation.Token))
        {
            return 1;
        }

        Console.WriteLine();
        Console.WriteLine($"完成。启动宿主与网关后用手机号 {phone} 登录；开发环境的验证码打印在宿主日志里。运营后台入口 /ops-api 同一手机号也可登录。");
        return 0;
    }

    private static bool TryParseArguments(string[] args, out string phone, out Guid tenantId, out string? error)
    {
        phone = DefaultPhone;
        tenantId = DevAccountSeeder.DefaultTenantId;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "-h" or "--help":
                    return false;
                case "--phone" when value is not null:
                    phone = value.Trim();
                    i++;
                    break;
                case "--tenant-id" when value is not null:
                    if (!Guid.TryParse(value, out tenantId))
                    {
                        error = $"--tenant-id 不是合法的 UUID：{value}";
                        return false;
                    }

                    i++;
                    break;
                default:
                    error = $"无法识别的参数：{args[i]}";
                    return false;
            }
        }

        if (phone.Length != 11 || phone[0] != '1' || !phone.All(char.IsAsciiDigit))
        {
            error = $"--phone 须为 11 位手机号：{phone}";
            return false;
        }

        return true;
    }

    private static void PrintUsage() => Console.WriteLine(
        $"""
         用法：dotnet run --project tools/Mes.DevBootstrap -- [--phone <手机号>] [--tenant-id <UUID>]
           或：./deploy/dev.sh bootstrap [--phone <手机号>] [--tenant-id <UUID>]

         仅用于本地开发库（appsettings.Development.json 中的连接串，可用环境变量 ConnectionStrings__* 覆盖）：
           1. 以 erp_owner 为宿主中的全部 DbContext 建表（已存在则跳过）；全新库把迁移脚本记为已执行，已有库执行待执行的迁移
           2. 登记开发账号，默认手机号 {DefaultPhone}、开发租户 {DevAccountSeeder.DefaultTenantId}
           3. 同一手机号登记为运营后台的超级管理员（平台层账号，与租户用户互不影响；已有超级管理员则跳过）
         """);

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Mes.slnx")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new InvalidOperationException("找不到仓库根目录（Mes.slnx）：请在仓库内执行。");
    }
}
