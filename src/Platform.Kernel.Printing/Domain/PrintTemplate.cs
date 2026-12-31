using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Printing.Domain;

/// <summary>
/// 打印模板（F-K08，BE-302），表 <c>kernel.print_template</c>：一个业务对象可有多套，其中至多一套为默认。
/// 版面（纸张与元素）整体存为 jsonb，由设计器编辑；字段只是版面里的键，渲染时从数据源取值。
/// </summary>
[Audited("kernel.print_template", Category = "config", LabelProperty = "Name")]
internal sealed class PrintTemplate : ITenantOwned, IVersioned
{
    public const int NameMaxLength = 50;

    private PrintTemplate()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string ObjectCode { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>默认模板：打印时没有指定模板就用它；一个对象至多一套。</summary>
    public bool IsDefault { get; private set; }

    /// <summary>系统模板：模块预置，不可编辑、不可删除，只能复制出可编辑的副本。</summary>
    public bool IsSystem { get; private set; }

    /// <summary>版面 JSON（jsonb）。可能是 v1（旧版）或 v2，读取见 <see cref="PrintLayoutDocument"/>。</summary>
    public string LayoutJson { get; private set; } = "";

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static PrintTemplate Create(string objectCode, string name, bool isDefault, PrintLayout layout, DateTimeOffset now, Guid userId) =>
        Create(objectCode, name, isDefault, PrintLayoutDocument.Serialize(layout), isSystem: false, now, userId);

    public static PrintTemplate Create(string objectCode, string name, bool isDefault, PrintLayoutV2 layout, bool isSystem, DateTimeOffset now, Guid userId) =>
        Create(objectCode, name, isDefault, PrintLayoutDocument.Serialize(layout), isSystem, now, userId);

    public static PrintTemplate Create(string objectCode, string name, bool isDefault, string layoutJson, bool isSystem, DateTimeOffset now, Guid userId)
    {
        var template = new PrintTemplate { Id = Guid.CreateVersion7(), ObjectCode = objectCode, IsSystem = isSystem, CreatedAt = now, CreatedBy = userId };
        template.Update(name, isDefault, layoutJson, now, userId);
        return template;
    }

    public void Update(string name, bool isDefault, PrintLayout layout, DateTimeOffset now, Guid userId) =>
        Update(name, isDefault, PrintLayoutDocument.Serialize(layout), now, userId);

    public void Update(string name, bool isDefault, PrintLayoutV2 layout, DateTimeOffset now, Guid userId) =>
        Update(name, isDefault, PrintLayoutDocument.Serialize(layout), now, userId);

    public void Update(string name, bool isDefault, string layoutJson, DateTimeOffset now, Guid userId)
    {
        Name = name.Trim();
        IsDefault = isDefault;
        LayoutJson = layoutJson;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>只改默认标记（设为默认不算编辑，系统模板也可以设为默认）。</summary>
    public void SetDefault(bool isDefault, DateTimeOffset now, Guid userId)
    {
        IsDefault = isDefault;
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
}
