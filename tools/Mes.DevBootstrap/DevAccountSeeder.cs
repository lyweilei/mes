using BaseData.Application.Units;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Identity.Accounts;
using Platform.Kernel.Accounts;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Mes.DevBootstrap;

/// <summary>
/// 经 <see cref="ITenantUserAccountRegistry"/>（与基础资料【用户】、租户开通同一入口）登记开发账号。
/// 租户开通（BE-402）就绪前没有租户记录，使用固定的开发租户 ID。
/// </summary>
internal sealed class DevAccountSeeder(IServiceProvider services, string ownerConnectionString)
{
    /// <summary>开发租户的固定 ID（形如 UUID v7，便于在日志与数据里一眼认出）。</summary>
    public static readonly Guid DefaultTenantId = Guid.Parse("01930000-0000-7000-8000-000000000001");

    /// <summary>
    /// 开发用户 ID 由手机号确定（末段为 0 + 11 位手机号）：同一手机号重复执行得到同一用户，换手机号则是同租户下的另一个用户。
    /// </summary>
    public static Guid UserIdFor(string phone) => Guid.Parse($"01930000-0000-7000-8000-0{phone}");

    public async Task<bool> RunAsync(Guid tenantId, string phone, CancellationToken cancellationToken)
    {
        var userId = UserIdFor(phone);

        // 已登记则不再登记：登记接口对占用的手机号只返回「已占用」，这里直接查表以便说明归属
        if (await FindByPhoneAsync(phone, cancellationToken) is { } existing)
        {
            if (existing.TenantId == tenantId && existing.UserId == userId)
            {
                if (existing.Status != "active")
                {
                    return Fail($"  账号 {phone} 已存在但已停用，无法登录；请执行 ./deploy/dev.sh reset 后重新初始化");
                }

                Console.WriteLine($"  账号 {phone} 已存在（租户 {tenantId}，用户 {userId}），跳过");
                await EnsureUserRowAsync(tenantId, userId, phone, cancellationToken);
                await EnsureRolesAsync(tenantId, userId, cancellationToken);
                await EnsureUnitsAsync(tenantId, cancellationToken);
                return true;
            }

            Console.WriteLine($"  手机号 {phone} 已登记在租户 {existing.TenantId}（用户 {existing.UserId}，状态 {existing.Status}），保持不变");
            return true;
        }

        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ITenantUserAccountRegistry>()
            .RegisterAsync(tenantId, userId, phone, cancellationToken);
        if (!result.IsSuccess)
        {
            return Fail($"  登记账号 {phone} 失败：{result.Error.Code}");
        }

        Console.WriteLine($"  已登记账号 {phone}（租户 {tenantId}，用户 {userId}）");
        await EnsureUserRowAsync(tenantId, userId, phone, cancellationToken);
        await EnsureRolesAsync(tenantId, userId, cancellationToken);
        await EnsureUnitsAsync(tenantId, cancellationToken);
        return true;
    }

    /// <summary>
    /// 在基础资料【用户】里补一行（BE-102 起用户资料在 <c>basedata.app_user</c>，登录账号只是映射）：第一个开发账号就是该租户唯一的租户管理员（账号 admin、姓名「租户管理员」，与开通租户时生成的一致），换手机号再执行时补的是普通用户。
    /// 表有强制行级安全，所以在事务内设置租户变量；已存在则不动。
    /// </summary>
    private async Task EnsureUserRowAsync(Guid tenantId, Guid userId, string phone, CancellationToken cancellationToken)
    {
        await using var dataSource = NpgsqlDataSource.Create(ownerConnectionString);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', $1, true)", connection, transaction))
        {
            setTenant.Parameters.Add(new NpgsqlParameter { Value = tenantId.ToString() });
            await setTenant.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO basedata.app_user (id, tenant_id, account, name, phone, is_enabled, is_tenant_admin, created_at, created_by, updated_at, updated_by)
            SELECT $1, $2,
                   CASE WHEN admin_missing THEN 'admin' ELSE $3 END,
                   CASE WHEN admin_missing THEN '租户管理员' ELSE '开发账号' END,
                   $3, true, admin_missing, now(), $1, now(), $1
            FROM (SELECT NOT EXISTS (SELECT 1 FROM basedata.app_user WHERE is_tenant_admin) AS admin_missing) AS state
            ON CONFLICT DO NOTHING
            """,
            connection,
            transaction);
        insert.Parameters.Add(new NpgsqlParameter { Value = userId });
        insert.Parameters.Add(new NpgsqlParameter { Value = tenantId });
        insert.Parameters.Add(new NpgsqlParameter { Value = phone });
        var inserted = await insert.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        Console.WriteLine(inserted > 0 ? $"  已补用户资料 {phone}" : $"  用户资料 {phone} 已存在，跳过");
    }

    /// <summary>
    /// 建好预置角色（已有则按当前权限目录同步），租户管理员放进「租户管理员」角色（BE-106）；与开通租户时基础资料做的一致。
    /// 普通开发账号不加角色，需要时在角色管理里分配。
    /// </summary>
    private async Task EnsureRolesAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);
        var roles = scope.ServiceProvider.GetRequiredService<IRoleProvisioning>();
        await roles.EnsurePresetRolesAsync(cancellationToken);

        if (await IsTenantAdminAsync(tenantId, userId, cancellationToken))
        {
            await roles.AddUserToPresetRoleAsync(PresetRoles.Admin, userId, cancellationToken);
            Console.WriteLine($"  已把 {userId} 放进预置角色「租户管理员」");
        }
    }

    /// <summary>预置常用计量单位（BE-113），与开通租户时基础资料做的一致；已有的不动。</summary>
    private async Task EnsureUnitsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);
        await scope.ServiceProvider.GetRequiredService<UnitService>().EnsureDefaultUnitsAsync(cancellationToken);
        Console.WriteLine("  已预置常用计量单位");
    }

    private async Task<bool> IsTenantAdminAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
    {
        await using var dataSource = NpgsqlDataSource.Create(ownerConnectionString);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', $1, true)", connection, transaction))
        {
            setTenant.Parameters.Add(new NpgsqlParameter { Value = tenantId.ToString() });
            await setTenant.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var query = new NpgsqlCommand("SELECT is_tenant_admin FROM basedata.app_user WHERE id = $1", connection, transaction);
        query.Parameters.Add(new NpgsqlParameter { Value = userId });
        return await query.ExecuteScalarAsync(cancellationToken) is true;
    }

    /// <summary>
    /// 运营后台的首个超级管理员（BE-401）：平台里还没有任何超级管理员时，把开发手机号登记为超级管理员。
    /// 生产部署用配置 <c>Identity:Operators:InitialSuperAdminPhone</c> 由宿主启动时初始化；这里以表属主直接写表，与建开发租户账号同理。
    /// </summary>
    public async Task<bool> EnsureOperatorAsync(string phone, CancellationToken cancellationToken)
    {
        await using var dataSource = NpgsqlDataSource.Create(ownerConnectionString);
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO platform.ops_account (id, phone, name, role, status, created_at, updated_at)
            SELECT gen_random_uuid(), $1, 'admin', 'super_admin', 'active', now(), now()
            WHERE NOT EXISTS (SELECT 1 FROM platform.ops_account WHERE role = 'super_admin')
            ON CONFLICT DO NOTHING
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = phone });
        var inserted = await command.ExecuteNonQueryAsync(cancellationToken);

        Console.WriteLine(inserted > 0 ? $"  已登记运营超级管理员 {phone}" : "  已有运营超级管理员，跳过");
        return true;
    }

    private static bool Fail(string message)
    {
        Console.Error.WriteLine(message);
        return false;
    }

    /// <summary>以表属主读平台账号表（只读，不经 BYPASSRLS 的 SystemDbContext）。</summary>
    private async Task<(Guid TenantId, Guid UserId, string Status)?> FindByPhoneAsync(string phone, CancellationToken cancellationToken)
    {
        await using var dataSource = NpgsqlDataSource.Create(ownerConnectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT tenant_id, user_id, status FROM platform.tenant_user_account WHERE phone = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = phone });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2))
            : null;
    }
}
