using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;
using Platform.Kernel.Forms;

namespace Platform.Kernel.Metadata.Domain;

/// <summary>
/// 表单设计（F-K02，BE-111），表 <c>kernel.form_definition</c>：一个业务对象可有多套，按角色分配；
/// 内容是布局（列数、分组、字段顺序、隐藏、只读、跨列、默认值），字段本身仍来自字段清单。
/// </summary>
[Audited("kernel.form_definition", Category = "config", LabelProperty = "Name")]
internal sealed class FormDefinition : ITenantOwned, IVersioned
{
    public const int NameMaxLength = 50;

    private FormDefinition()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string BusinessObjectCode { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>默认表单：用户的角色没有命中任何一套时使用；一个对象至多一套。</summary>
    public bool IsDefault { get; private set; }

    /// <summary>使用本套表单的角色；一个角色在一个对象下至多属于一套表单。</summary>
    public IReadOnlyList<Guid> RoleIds { get; private set; } = [];

    public int Columns { get; private set; }

    public IReadOnlyList<FormLayoutGroup> Groups { get; private set; } = [];

    /// <summary>明细子表的设计。</summary>
    public IReadOnlyList<FormLayoutDetail> Details { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static FormDefinition Create(
        string businessObjectCode, string name, bool isDefault, IReadOnlyList<Guid> roleIds, int columns,
        IReadOnlyList<FormLayoutGroup> groups, IReadOnlyList<FormLayoutDetail> details, DateTimeOffset now, Guid userId)
    {
        var form = new FormDefinition { Id = Guid.CreateVersion7(), BusinessObjectCode = businessObjectCode, CreatedAt = now, CreatedBy = userId };
        form.Update(name, isDefault, roleIds, columns, groups, details, now, userId);
        return form;
    }

    public void Update(
        string name, bool isDefault, IReadOnlyList<Guid> roleIds, int columns, IReadOnlyList<FormLayoutGroup> groups, IReadOnlyList<FormLayoutDetail> details, DateTimeOffset now, Guid userId)
    {
        Name = name.Trim();
        IsDefault = isDefault;
        RoleIds = roleIds;
        Columns = columns;
        Groups = groups;
        Details = details;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>另一套被设为默认时，本套不再是默认。</summary>
    public void ClearDefault(DateTimeOffset now, Guid userId)
    {
        IsDefault = false;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>应用到字段清单上的布局。表单代码 <c>{对象}.{ID}</c>；修订后缀随设计的版本变化，前端缓存据此失效。</summary>
    public FormLayout ToLayout() => new()
    {
        FormCode = $"{BusinessObjectCode}.f{Id:N}",
        RevisionSuffix = $".f{Id.ToString("N")[^8..]}{Version}",
        Columns = Columns,
        Groups = Groups,
        Details = Details,
    };
}
