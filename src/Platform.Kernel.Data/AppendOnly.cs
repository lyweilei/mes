namespace Platform.Kernel.Data;

/// <summary>
/// 只追加表的 SQL（操作日志，F-K10「不可修改、不可删除」）：触发器拒绝 UPDATE / DELETE / TRUNCATE，对所有角色（含表属主）生效；
/// 再收回应用与平台角色的修改权限，纵深防御。由 <see cref="TenantMigrationsSqlGenerator"/> 在建 <c>IAppendOnly</c> 实体的表时追加，全部可重复执行。
/// </summary>
public static class AppendOnly
{
    /// <summary>触发器函数（建在 <c>kernel</c> schema）。</summary>
    public const string FunctionName = "kernel.reject_modification";

    public static IReadOnlyList<string> Statements(string qualifiedTable, string tableName) =>
    [
        "CREATE OR REPLACE FUNCTION " + FunctionName + "() RETURNS trigger LANGUAGE plpgsql AS $$ "
            + "BEGIN RAISE EXCEPTION '% 是只追加的表，不能修改或删除', TG_TABLE_NAME USING ERRCODE = 'insufficient_privilege'; END $$",
        $"DROP TRIGGER IF EXISTS tr_{tableName}_append_only ON {qualifiedTable}",
        $"CREATE TRIGGER tr_{tableName}_append_only BEFORE UPDATE OR DELETE ON {qualifiedTable} FOR EACH ROW EXECUTE FUNCTION {FunctionName}()",
        $"DROP TRIGGER IF EXISTS tr_{tableName}_no_truncate ON {qualifiedTable}",
        $"CREATE TRIGGER tr_{tableName}_no_truncate BEFORE TRUNCATE ON {qualifiedTable} FOR EACH STATEMENT EXECUTE FUNCTION {FunctionName}()",
        $"REVOKE UPDATE, DELETE, TRUNCATE ON {qualifiedTable} FROM erp_app, erp_platform",
    ];
}
