using BuildingBlocks.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql.EntityFrameworkCore.PostgreSQL.Migrations;

namespace Platform.Kernel.Data;

/// <summary>
/// 租户上下文的迁移 SQL 生成器：建表时如果表含 <c>tenant_id</c> 列，紧接着启用 RLS 并建立 <c>tenant_isolation</c> 策略
/// （docs/standards/06 §7「迁移基类自动生成，不手写」）。迁移、<c>GenerateCreateScript</c> 与 <c>EnsureCreated</c> 都经过这里。
/// 只注册给 <see cref="TenantDbContext"/>。
/// </summary>
/// <remarks>以装饰方式包装 Npgsql 的生成器（在操作列表中插入 SQL 操作），不继承它，避免依赖 EF 内部 API。</remarks>
internal sealed class TenantMigrationsSqlGenerator(IServiceProvider services, MigrationsSqlGeneratorDependencies dependencies)
    : IMigrationsSqlGenerator
{
    private readonly NpgsqlMigrationsSqlGenerator _inner = ActivatorUtilities.CreateInstance<NpgsqlMigrationsSqlGenerator>(services, dependencies);

    public IReadOnlyList<MigrationCommand> Generate(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model = null,
        MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
    {
        ArgumentNullException.ThrowIfNull(operations);
        return _inner.Generate(AppendRowLevelSecurity(operations, model), model, options);
    }

    private List<MigrationOperation> AppendRowLevelSecurity(IReadOnlyList<MigrationOperation> operations, IModel? model)
    {
        var result = new List<MigrationOperation>(operations.Count);
        foreach (var operation in operations)
        {
            result.Add(operation);

            if (operation is CreateTableOperation createTable
                && createTable.Columns.Any(column => column.Name == TenantDbContext.TenantColumnName))
            {
                var table = dependencies.SqlGenerationHelper.DelimitIdentifier(createTable.Name, createTable.Schema);
                result.AddRange(RowLevelSecurity.EnableStatements(table).Select(sql => new SqlOperation { Sql = sql + dependencies.SqlGenerationHelper.StatementTerminator }));

                // 只追加的表（操作日志）：拒绝修改 / 删除 / 清空
                if (IsAppendOnly(model, createTable))
                {
                    result.AddRange(AppendOnly.Statements(table, createTable.Name).Select(sql => new SqlOperation { Sql = sql + dependencies.SqlGenerationHelper.StatementTerminator }));
                }
            }
        }

        return result;
    }

    private static bool IsAppendOnly(IModel? model, CreateTableOperation createTable) =>
        model?.GetEntityTypes().Any(type =>
            type.GetTableName() == createTable.Name
            && type.GetSchema() == createTable.Schema
            && typeof(IAppendOnly).IsAssignableFrom(type.ClrType)) == true;
}
