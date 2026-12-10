namespace BaseData.Contracts.Materials;

/// <summary>物料业务对象（PRD F-B03）。Phase 0 为简化版：编码、名称、单位文本（task.md BE-012），M1 补全（BE-1xx）。</summary>
public static class MaterialObject
{
    /// <summary>业务对象代码，用于字段管理、表单 / 列表 Schema 等内核接口的 <c>objectCode</c>。</summary>
    public const string Code = "basedata.material";

    /// <summary>带 schema 的表名。</summary>
    public const string TableName = "basedata.material";
}
