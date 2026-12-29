using BuildingBlocks.Auditing;
using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Domain;

/// <summary>
/// 已保存的列表视图（F-K03，契约 §5.3），表 <c>kernel.list_view</c>：列 + 筛选 + 排序。
/// 个人视图只有创建者可见、可改；公共视图由有发布权限的人维护，租户内所有人可读。
/// </summary>
[Audited("kernel.list_view", Category = "config", LabelProperty = "Name")]
internal sealed class SavedListView : ITenantOwned, IVersioned
{
    public const int NameMaxLength = 50;

    private SavedListView()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>业务对象代码，如 <c>basedata.material</c>。</summary>
    public string BusinessObjectCode { get; private set; } = "";

    public string Name { get; private set; } = "";

    public ListViewScope Scope { get; private set; }

    /// <summary>创建者；个人视图的所有者。</summary>
    public Guid OwnerUserId { get; private set; }

    public IReadOnlyList<ListColumn> Columns { get; private set; } = [];

    public IReadOnlyList<FilterCondition>? Filters { get; private set; }

    public IReadOnlyList<SortSpec>? Sort { get; private set; }

    public ListViewSettings? Settings { get; private set; }

    public void SetSettings(ListViewSettings settings) => Settings = settings;

    public void Publish() => Scope = ListViewScope.Public;

    public bool IsVisibleTo(Guid userId) =>
        OwnerUserId == userId || (Scope == ListViewScope.Public
            && (Settings?.AudienceUserIds is not { Count: > 0 } audience || audience.Contains(userId)));

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public static string ScopeToStore(ListViewScope scope) => scope == ListViewScope.Public ? "public" : "personal";

    public static ListViewScope ScopeFromStore(string value) => value == "public" ? ListViewScope.Public : ListViewScope.Personal;

    public static SavedListView Create(
        string businessObjectCode, string name, ListViewScope scope, IReadOnlyList<ListColumn> columns,
        IReadOnlyList<FilterCondition>? filters, IReadOnlyList<SortSpec>? sort, DateTimeOffset now, Guid userId)
    {
        var view = new SavedListView
        {
            Id = Guid.CreateVersion7(),
            BusinessObjectCode = businessObjectCode,
            Scope = scope,
            OwnerUserId = userId,
            CreatedAt = now,
            CreatedBy = userId,
        };
        view.Apply(name, columns, filters, sort, now, userId);
        return view;
    }

    /// <summary>修改名称与内容，保留原所有者。</summary>
    public void Update(
        string name, IReadOnlyList<ListColumn> columns, IReadOnlyList<FilterCondition>? filters, IReadOnlyList<SortSpec>? sort,
        DateTimeOffset now, Guid userId) => Apply(name, columns, filters, sort, now, userId);

    private void Apply(
        string name, IReadOnlyList<ListColumn> columns, IReadOnlyList<FilterCondition>? filters, IReadOnlyList<SortSpec>? sort,
        DateTimeOffset now, Guid userId)
    {
        Name = name.Trim();
        Columns = columns;
        Filters = filters is { Count: > 0 } ? filters : null;
        Sort = sort is { Count: > 0 } ? sort : null;
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}
