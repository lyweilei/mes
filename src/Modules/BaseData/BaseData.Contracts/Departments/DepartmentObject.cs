namespace BaseData.Contracts.Departments;

/// <summary>部门业务对象代码（F-B07），用作引用字段（如部门的上级、用户的所属部门）的 <c>ReferenceOptions.ObjectCode</c>。</summary>
public static class DepartmentObject
{
    public const string Code = "basedata.department";

    /// <summary>带 schema 的表名。</summary>
    public const string TableName = "basedata.department";
}
