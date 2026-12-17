using System.Text.Json.Nodes;
using BuildingBlocks.Errors;

namespace Platform.Kernel.ConfigPackages;

/// <summary>
/// 配置包的一条配置（BE-406，PRD F-O05）。<see cref="Key"/> 是它在本分区内的自然键（如 <c>basedata.material/ext.color</c>），
/// 导入时按它匹配目标租户已有的配置；<see cref="Content"/> 不含任何租户私有的 ID、版本号与时间戳，
/// 所以同一份配置导出两次结果相同，可直接逐项比较出差异。
/// </summary>
/// <param name="Key">分区内唯一的自然键。</param>
/// <param name="Label">给人看的名称（差异页展示用，不参与比较）。</param>
/// <param name="Content">配置内容。</param>
/// <param name="Warnings">导出时发现的不可移植之处（资源键），如审批节点指定了具体用户；随配置项带进包里，差异页提示。</param>
public sealed record ConfigItem(string Key, string Label, JsonObject Content, IReadOnlyList<string>? Warnings = null);

/// <summary>导入的执行者与时间。</summary>
/// <param name="ActorId">执行导入的运营账号。</param>
/// <param name="Now">本次导入的统一时间。</param>
public sealed record ConfigApplyContext(Guid ActorId, DateTimeOffset Now);

/// <summary>某一项导入时的提示（如引用的角色在目标租户不存在、已按停用处理）。</summary>
/// <param name="Key">配置项键。</param>
/// <param name="MessageKey">资源键。</param>
public sealed record ConfigApplyWarning(string Key, string MessageKey);

/// <summary>一个分区的导入结果。</summary>
/// <param name="Created">新建的项数。</param>
/// <param name="Updated">覆盖更新的项数。</param>
/// <param name="Warnings">提示。</param>
public sealed record ConfigApplyOutcome(int Created, int Updated, IReadOnlyList<ConfigApplyWarning> Warnings);

/// <summary>
/// 配置包的一个分区（字段、表单、视图、编码规则、审批流、角色权限、打印模板、通知规则），由对应的内核能力实现。
/// 两个方法都在调用方已设好的租户上下文内执行：导出读当前租户，导入写当前租户。配置包不含业务数据。
/// </summary>
public interface IConfigPackageSection
{
    /// <summary>分区代码（配置包 JSON 里的键，也是差异页的分组）。</summary>
    string Code { get; }

    /// <summary>导入顺序，小的先导入（角色先于引用角色的表单、审批流与通知规则）。</summary>
    int Order { get; }

    /// <summary>配置项内容对应的自然键（与导出时的 <see cref="ConfigItem.Key"/> 同一规则）。导入以内容为准，所以键与内容不符的项（手工改过的上传包）会被拒绝，免得预览与实际覆盖的对象不一致。</summary>
    string? IdentityOf(JsonObject content);

    /// <summary>导出当前租户的全部配置，按键排序。</summary>
    Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 把配置导入当前租户：键已存在则覆盖，不存在则新建，<b>不删除</b>包里没有的配置。同一批在一个事务内，
    /// 任何一项不合法则整个分区不写入。必须幂等。
    /// </summary>
    Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken);
}

/// <summary>
/// 配置里引用角色时的可移植写法：预置角色用 <c>preset:&lt;键&gt;</c>，自定义角色用 <c>role:&lt;名称&gt;</c>（角色 ID 在租户之间不同）。
/// 由权限内核实现，在当前租户内转换。
/// </summary>
public interface IConfigRoleReferences
{
    /// <summary>角色 ID → 可移植引用；不存在的 ID 不在结果里。</summary>
    Task<IReadOnlyDictionary<Guid, string>> ToReferencesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken);

    /// <summary>可移植引用 → 当前租户的角色 ID；找不到的引用不在结果里。</summary>
    Task<IReadOnlyDictionary<string, Guid>> ResolveAsync(IReadOnlyCollection<string> references, CancellationToken cancellationToken);
}

/// <summary>配置包分区代码。</summary>
public static class ConfigSections
{
    public const string Roles = "roles";
    public const string Fields = "fields";
    public const string Forms = "forms";
    public const string Views = "views";
    public const string Numbering = "numbering";
    public const string Approval = "approval";
    public const string Print = "print";
    public const string Notifications = "notifications";
}

/// <summary>配置包的 JSON 格式版本（包内容的结构，不是包的版本号）；读到比本实现更新的格式时拒绝导入。</summary>
public static class ConfigPackageFormat
{
    public const int Current = 1;
}
