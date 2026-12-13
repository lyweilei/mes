using System.Linq.Expressions;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Data;

/// <summary>
/// 租户数据的 DbContext 基类（方案 §3.3 第一层防护）。每个模块派生一个，对应自己的 schema，通过
/// <see cref="KernelDataServiceCollectionExtensions.AddTenantDbContext{TContext}"/> 注册（应用角色 <c>erp_app</c>，受 RLS 约束）。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>表名默认为实体类型名的单数蛇形（<c>MaterialCategory</c> → <c>material_category</c>）</item>
/// <item>所有实体必须实现 <see cref="ITenantOwned"/>（T2），否则建模时抛出异常</item>
/// <item>每个租户实体自动追加名为 <see cref="TenantFilterName"/> 的全局查询过滤器；租户未确定时查询结果为空</item>
/// <item><c>tenant_id</c> 由 <see cref="TenantSaveChangesInterceptor"/> 在新增时填写，保存后不可修改</item>
/// <item>事务开始时由 <see cref="TenantTransactionInterceptor"/> 设置事务级 RLS 变量；保存一律包在事务里</item>
/// <item>实现 <see cref="IExtensible"/> 的实体自动映射 <c>ext jsonb</c> 列与 GIN 索引（<see cref="ExtensionColumn"/>）</item>
/// <item>实现 <see cref="IVersioned"/> 的实体自动以 <c>xmin</c> 为并发令牌（<see cref="RowVersion"/>）；保存时的并发冲突一律抛出
/// <see cref="ConcurrencyConflictException"/>（不依赖 EF 的用例层也能捕获）</item>
/// <item>查询也必须在事务内（<see cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/>），否则 <see cref="TenantCommandInterceptor"/> 抛出异常</item>
/// </list>
/// </remarks>
public abstract class TenantDbContext : DbContext
{
    /// <summary>租户全局过滤器的名称。模块可以另加自己的命名过滤器，不会覆盖它。</summary>
    public const string TenantFilterName = "TenantIsolation";

    /// <summary>租户列名（docs/standards/06 §5）。</summary>
    public const string TenantColumnName = "tenant_id";

    protected TenantDbContext(DbContextOptions options, ITenantContext tenantContext)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        TenantContext = tenantContext;

        // EF 默认单条语句的 SaveChanges 不开事务；RLS 变量只在事务内设置，不开事务就写不进去
        Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
    }

    /// <summary>本模块的 schema，即模块代码（docs/standards/06 §1）。</summary>
    public abstract string Schema { get; }

    internal ITenantContext TenantContext { get; }

    /// <summary>供全局过滤器引用：EF 会把它参数化，每个上下文实例取自己的租户。</summary>
    protected Guid? CurrentTenantId => TenantContext.TenantId;

    /// <summary>
    /// 在事务内执行 <paramref name="action"/>：已有事务时直接复用，否则开启一个并在成功后提交（失败时随释放回滚）。
    /// 读写用例都应经由它（或后续的用例管道）访问数据库。
    /// </summary>
    /// <remarks>
    /// <b>跨模块事务</b>：同一请求（DI 作用域）内，先开启事务的上下文是「主事务」，其他模块的 <see cref="TenantDbContext"/>
    /// 在其执行期间调用本方法时<b>加入同一个连接与事务</b>，随主事务一起提交或回滚（例如审批回调里业务模块改单据状态）。
    /// 加入方不会自行提交；加入方的上下文必须尚未使用过自己的连接。
    /// </remarks>
    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        ExecuteInTransactionAsync(action, static _ => true, cancellationToken);

    /// <summary>
    /// 同 <see cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/>，但 <paramref name="commitWhen"/> 对结果返回
    /// <see langword="false"/>（如失败的 <c>Result</c>）时回滚事务，包括加入该事务的其他模块已写入的数据。
    /// </summary>
    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(commitWhen);

        var ambient = this.GetService<AmbientTransaction>();
        if (Database.CurrentTransaction is { } current)
        {
            // 复用本上下文已有的事务（含外层 ExecuteInTransactionAsync 开的）：提交条件不成立或抛出异常时标记整个事务只能回滚，
            // 否则外层只看自己的结果（或捕获异常后继续），会把内层已保存的数据提交掉
            var owner = ambient.Current is { } open && ReferenceEquals(open.Transaction, current.GetDbTransaction()) ? open : null;
            try
            {
                var result = await action(cancellationToken).ConfigureAwait(false);
                if (!commitWhen(result) && owner is not null)
                {
                    owner.RollbackOnly = true;
                }

                return result;
            }
            catch
            {
                if (owner is not null)
                {
                    owner.RollbackOnly = true;
                }

                throw;
            }
        }

        if (ambient.Current is { } shared)
        {
            return await JoinAsync(shared, action, commitWhen, cancellationToken).ConfigureAwait(false);
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var started = new AmbientTransaction.Shared(Database.GetDbConnection(), transaction.GetDbTransaction());
        ambient.Current = started;
        try
        {
            var result = await action(cancellationToken).ConfigureAwait(false);
            if (started.RollbackOnly)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return commitWhen(result)
                    ? throw new InvalidOperationException("事务内的嵌套调用已要求回滚（返回了失败结果或抛出了异常），外层不能再当作成功提交；请把嵌套调用的失败向外传递，不要吞掉。")
                    : result;
            }

            if (commitWhen(result))
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        finally
        {
            ambient.Current = null;
        }
    }

    private async Task<T> JoinAsync<T>(AmbientTransaction.Shared shared, Func<CancellationToken, Task<T>> action, Func<T, bool> commitWhen, CancellationToken cancellationToken)
    {
        // 借用主事务的连接；用完把连接还原成自己的，避免主事务结束后继续使用已归还的连接
        Database.SetDbConnection(shared.Connection);
        await Database.UseTransactionAsync(shared.Transaction, cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await action(cancellationToken).ConfigureAwait(false);
            if (!commitWhen(result))
            {
                shared.RollbackOnly = true;
            }

            return result;
        }
        catch
        {
            // 外层可能捕获这个异常后继续返回成功：事务里已有这段调用写入的数据，必须只能回滚
            shared.RollbackOnly = true;
            throw;
        }
        finally
        {
            await Database.UseTransactionAsync(null, CancellationToken.None).ConfigureAwait(false);
            Database.SetDbConnection(null);
        }
    }

    /// <inheritdoc cref="ExecuteInTransactionAsync{T}(Func{CancellationToken, Task{T}}, CancellationToken)"/>
    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);

        return ExecuteInTransactionAsync(
            async token =>
            {
                await action(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <summary>
    /// 以客户端带回的版本作为并发检查的原值（docs/standards/01 §6）：随后的保存若发现记录已被他人修改或删除，抛出
    /// <see cref="ConcurrencyConflictException"/>。版本超出 <c>xmin</c> 的取值范围时直接抛出同一异常（不可能与任何记录一致）。
    /// </summary>
    public void ExpectVersion<TEntity>(TEntity entity, long version)
        where TEntity : class, IVersioned
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (!RowVersion.TryConvert(version, out var expected))
        {
            throw new ConcurrencyConflictException($"版本 {version} 超出 xmin 的取值范围。");
        }

        Entry(entity).Property(nameof(IVersioned.Version)).OriginalValue = expected;
    }

    /// <inheritdoc />
    /// <exception cref="ConcurrencyConflictException">乐观并发冲突（替代 EF 的 <see cref="DbUpdateConcurrencyException"/>）。</exception>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw ToConflict(exception);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ConcurrencyConflictException">乐观并发冲突（替代 EF 的 <see cref="DbUpdateConcurrencyException"/>）。</exception>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw ToConflict(exception);
        }
    }

    /// <summary>派生类在此配置实体（通常 <c>ApplyConfigurationsFromAssembly</c>）。</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    /// <summary>
    /// 约定：<see cref="System.Text.Json.Nodes.JsonObject"/> 一律是 jsonb 标量（自定义字段的 <c>ext</c> 列），
    /// 否则 EF 会把它当成导航到另一个实体。派生类覆盖时必须调用基类实现。
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        base.ConfigureConventions(configurationBuilder);
        ExtensionColumn.ConfigureConventions(configurationBuilder);
    }

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        ConfigureModel(modelBuilder);
        ApplyTenantIsolation(modelBuilder);
    }

    private void ApplyTenantIsolation(ModelBuilder modelBuilder)
    {
        var violations = new List<string>();

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(type => !type.IsOwned()).ToList())
        {
            if (!typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType))
            {
                violations.Add(entityType.ClrType.FullName ?? entityType.Name);
                continue;
            }

            // 继承层次中只在根类型上配置（EF 要求过滤器定义在根上）
            if (entityType.BaseType is not null)
            {
                continue;
            }

            var entity = modelBuilder.Entity(entityType.ClrType);

            // 表名默认取实体类型名的单数蛇形（docs/standards/06 §3），不随 DbSet 属性名变成复数；显式 ToTable 的保持不变
            var tableNameSource = ((IConventionEntityType)entityType).GetTableNameConfigurationSource();
            if (tableNameSource is null || tableNameSource == ConfigurationSource.Convention)
            {
                entity.ToTable(SnakeCase.Convert(entityType.ClrType.Name));
            }

            var tenantProperty = entity.Property(nameof(ITenantOwned.TenantId));
            tenantProperty.HasColumnName(TenantColumnName).IsRequired().ValueGeneratedNever();
            tenantProperty.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

            entity.HasQueryFilter(TenantFilterName, BuildTenantFilter(entityType.ClrType));

            // 可扩展业务对象：ext jsonb + GIN 索引（docs/standards/06 §4 §6，ADR 0009）
            if (typeof(IExtensible).IsAssignableFrom(entityType.ClrType))
            {
                ExtensionColumn.Configure(entity, entityType.GetTableName() ?? SnakeCase.Convert(entityType.ClrType.Name));
            }

            // 乐观并发：xmin 为并发令牌（docs/standards/06 §5，ADR 0018）
            if (typeof(IVersioned).IsAssignableFrom(entityType.ClrType))
            {
                RowVersion.Configure(entity);
            }
        }

        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} 中的实体必须实现 {nameof(ITenantOwned)}（docs/standards/01 §5 T2）：{string.Join("、", violations)}");
        }
    }

    private static ConcurrencyConflictException ToConflict(DbUpdateConcurrencyException exception)
    {
        var entities = string.Join("、", exception.Entries.Select(entry => entry.Metadata.ClrType.Name).Distinct(StringComparer.Ordinal));
        return new ConcurrencyConflictException($"{entities} 已被他人修改或删除。", exception);
    }

    /// <summary>构造 <c>entity =&gt; (Guid?)entity.TenantId == this.CurrentTenantId</c>。</summary>
    private LambdaExpression BuildTenantFilter(Type clrType)
    {
        var entity = Expression.Parameter(clrType, "entity");
        var tenantId = Expression.Convert(Expression.Property(entity, nameof(ITenantOwned.TenantId)), typeof(Guid?));
        var current = Expression.Property(Expression.Constant(this), nameof(CurrentTenantId));
        return Expression.Lambda(Expression.Equal(tenantId, current), entity);
    }
}
