namespace BaseData.Contracts.Users;

/// <summary>用户业务对象（F-B09）：Schema 记录对象，也是引用字段（如部门负责人、工序的报工权限）的 <c>reference.objectCode</c>。</summary>
public static class UserObject
{
    public const string Code = "basedata.user";

    /// <summary>带 schema 的表名（<c>user</c> 是 PostgreSQL 保留字，表名为 <c>app_user</c>）。</summary>
    public const string TableName = "basedata.app_user";
}
