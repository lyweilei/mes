namespace BaseData.Application.Import;

/// <summary>
/// 导入时把文件里的显示文本解析成记录 ID（ADR 0071 #4：内核只给文本，由模块判定匹配规则）。
/// 每个方法自带事务；返回 ID 列表是为了让调用方区分「找不到」（空）与「重名」（多于一条）。
/// </summary>
public interface IImportLookup
{
    /// <summary>计量单位：先按编码精确匹配，没有再按名称匹配。</summary>
    Task<IReadOnlyList<Guid>> FindUnitsAsync(string text, CancellationToken cancellationToken);

    /// <summary>物料分类：先按编码精确匹配，没有再按名称匹配。</summary>
    Task<IReadOnlyList<Guid>> FindCategoriesAsync(string text, CancellationToken cancellationToken);

    /// <summary>物料：按编码精确匹配（编码租户内唯一）；结果里不存在的编码没有键。</summary>
    Task<IReadOnlyDictionary<string, Guid>> FindMaterialsByCodeAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);

    /// <summary>物料编码是否已存在。</summary>
    Task<bool> MaterialCodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>BOM 编码是否已存在。</summary>
    Task<bool> BomCodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>部门：先按编码精确匹配，没有再按名称匹配。</summary>
    Task<IReadOnlyList<Guid>> FindDepartmentsAsync(string text, CancellationToken cancellationToken);

    /// <summary>用户账号是否已存在（租户内唯一）。</summary>
    Task<bool> UserAccountExistsAsync(string account, CancellationToken cancellationToken);
}
