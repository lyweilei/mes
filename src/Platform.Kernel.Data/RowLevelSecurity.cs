namespace Platform.Kernel.Data;

/// <summary>
/// 租户表的 RLS 语句（docs/standards/06 §7）。由 <see cref="TenantMigrationsSqlGenerator"/> 在建表时自动追加，迁移中不手写。
/// 全部语句可重复执行（docs/standards/06 §8）。
/// </summary>
public static class RowLevelSecurity
{
    /// <summary>策略名，每张租户表一条。</summary>
    public const string PolicyName = "tenant_isolation";

    /// <summary>
    /// 策略谓词。变量未设置（<c>NULL</c>）或在本连接上被事务级设置过后已失效（空串）时都得到 <c>NULL</c>，
    /// 比较结果为空集而不是报错放行（失败即关闭）。
    /// </summary>
    public const string Predicate =
        TenantDbContext.TenantColumnName + " = NULLIF(current_setting('" + TenantTransactionInterceptor.TenantSettingName + "', true), '')::uuid";

    /// <summary>为一张表启用并强制 RLS、（重新）建立租户隔离策略。标识符须已加引号。</summary>
    /// <param name="qualifiedTable">带 schema 且已转义的表名，如 <c>"basedata"."material"</c>。</param>
    public static IReadOnlyList<string> EnableStatements(string qualifiedTable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedTable);

        return
        [
            $"ALTER TABLE {qualifiedTable} ENABLE ROW LEVEL SECURITY",
            $"ALTER TABLE {qualifiedTable} FORCE ROW LEVEL SECURITY",
            $"DROP POLICY IF EXISTS {PolicyName} ON {qualifiedTable}",
            $"CREATE POLICY {PolicyName} ON {qualifiedTable} USING ({Predicate}) WITH CHECK ({Predicate})",
        ];
    }
}
