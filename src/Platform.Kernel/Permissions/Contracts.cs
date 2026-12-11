namespace Platform.Kernel.Permissions;

/// <summary>数据权限范围（PRD F-K07）。多个角色 / 多个部门时取并集。</summary>
public enum DataScopeKind
{
    /// <summary>本人：自己创建 / 自己就是该记录。</summary>
    Self,

    /// <summary>所属部门：用户所属的全部部门。</summary>
    Department,

    /// <summary>所属部门及下级部门。</summary>
    DepartmentAndChildren,

    /// <summary>全部。</summary>
    All,
}

/// <summary>字段权限（PRD F-K07）。</summary>
public enum FieldAccessKind
{
    /// <summary>隐藏：接口不返回、不接受。</summary>
    Hidden,

    /// <summary>只读。</summary>
    ReadOnly,

    /// <summary>可编辑（默认）。</summary>
    Editable,
}

/// <summary>当前用户对某业务对象的数据范围（已合并全部角色与部门）。</summary>
/// <param name="All">可见全部。</param>
/// <param name="Self">可见本人那条（用户对象即自己；单据即自己创建的）。</param>
/// <param name="DepartmentIds">可见这些部门（含按角色展开的下级部门）。<see cref="All"/> 时为空。</param>
public sealed record DataScope(bool All, bool Self, IReadOnlySet<Guid> DepartmentIds)
{
    public static DataScope Everything { get; } = new(true, false, new HashSet<Guid>());

    public static DataScope Nothing { get; } = new(false, false, new HashSet<Guid>());
}

/// <summary>当前用户对一个业务对象各字段的权限；没有出现的字段为可编辑。</summary>
public sealed class FieldAccess(IReadOnlyDictionary<string, FieldAccessKind> restrictions)
{
    public static FieldAccess Unrestricted { get; } = new(new Dictionary<string, FieldAccessKind>());

    public IReadOnlyDictionary<string, FieldAccessKind> Restrictions { get; } = restrictions;

    public FieldAccessKind Of(string fieldKey) => Restrictions.TryGetValue(fieldKey, out var access) ? access : FieldAccessKind.Editable;

    public bool IsHidden(string fieldKey) => Of(fieldKey) == FieldAccessKind.Hidden;
}

/// <summary>当前用户的功能权限（已合并全部角色）。</summary>
/// <param name="IsAdmin">是否租户管理员角色：拥有全部功能权限、全部数据、所有字段可写。</param>
/// <param name="Codes">拥有的权限项；<see cref="IsAdmin"/> 时不逐项列出。</param>
public sealed record EffectivePermissions(bool IsAdmin, IReadOnlySet<string> Codes)
{
    public static EffectivePermissions None { get; } = new(false, new HashSet<string>());

    public bool Has(string code) => IsAdmin || Codes.Contains(code);
}
