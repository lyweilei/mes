namespace Platform.Kernel.Modularity;

/// <summary>功能权限项，如 <c>basedata.material.create</c>。显示名资源键为 <c>perm.{Code}</c>（docs/standards/05）。</summary>
public sealed record PermissionDefinition(string Code)
{
    /// <summary>默认拥有本权限的预置角色（<see cref="Permissions.PresetRoles"/> 的键）。租户管理员隐含全部权限，不必列出；租户可复制预置角色后修改。</summary>
    public IReadOnlyList<string> PresetRoles { get; init; } = [];

    /// <summary>显示名资源键。</summary>
    public string NameKey => $"perm.{Code}";
}

/// <summary>菜单树节点。显示名资源键为 <c>menu.{Code}</c>（docs/standards/05）。</summary>
/// <param name="Code">菜单代码，如 <c>basedata.material</c>。</param>
/// <param name="ParentCode">上级菜单代码；顶级菜单为 <see langword="null"/>。</param>
/// <param name="Route">前端路由；目录节点为 <see langword="null"/>。</param>
/// <param name="PermissionCode">可见所需的权限项；不需要权限时为 <see langword="null"/>。</param>
/// <param name="Order">同级排序，小的在前。</param>
public sealed record MenuDefinition(string Code, string? ParentCode, string? Route, string? PermissionCode, int Order)
{
    /// <summary>显示名资源键。</summary>
    public string TitleKey => $"menu.{Code}";
}

/// <summary>
/// 可扩展业务对象（支持自定义字段），由元数据内核登记（BE-008，ADR 0009）。
/// 对象的表必须有 <c>ext jsonb</c> 列与 GIN 索引：实体实现 <c>BuildingBlocks.Metadata.IExtensible</c> 即由数据层自动映射。
/// </summary>
/// <param name="Code">业务对象代码，如 <c>basedata.material</c>。</param>
/// <param name="TableName">带 schema 的表名，如 <c>basedata.material</c>；schema 必须是本模块代码。</param>
public sealed record BusinessObjectDefinition(string Code, string TableName)
{
    /// <summary>预置字段（代码中定义的列），按显示顺序。租户不能删除，也不能改类型。</summary>
    public IReadOnlyList<SystemFieldDefinition> SystemFields { get; init; } = [];

    /// <summary>仅供列表查询和导出的只读列，追加在自定义字段之后，不参与表单和写入。</summary>
    public IReadOnlyList<SystemFieldDefinition> ListOnlyFields { get; init; } = [];

    /// <summary>
    /// 明细子表（契约 §4.4，ADR 0059）：主从对象（如 BOM）的表单 Schema 据此带出子表，行对象是另一个已登记的业务对象
    /// （行的自定义字段与字段权限都按行对象配置）。没有明细的对象不声明。
    /// </summary>
    public IReadOnlyList<DetailDefinition> Details { get; init; } = [];

    /// <summary>
    /// 是否开放自定义字段，默认开放。选择器子表的行对象不开放（契约 §4.4，ADR 0064 #2）：
    /// 创建自定义字段被拒绝（<c>kernel.field.custom_disabled</c>）；业务对象清单仍列出它，因为角色的字段权限（隐藏 / 只读）要按它配置。
    /// </summary>
    public bool CustomFieldsEnabled { get; init; } = true;

    /// <summary>预置字段的显示名资源键：<c>field.{对象代码}.{字段键的蛇形}</c>（docs/standards/05 §2）。</summary>
    public string FieldLabelKey(SystemFieldDefinition field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return $"field.{Code}.{SnakeCaseKey(field.Key)}";
    }

    private static string SnakeCaseKey(string key)
    {
        var builder = new System.Text.StringBuilder(key.Length + 4);
        foreach (var current in key)
        {
            if (char.IsUpper(current))
            {
                builder.Append('_').Append(char.ToLowerInvariant(current));
            }
            else
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }
}

/// <summary>明细子表声明：子表键、行对象与行数限制。</summary>
/// <param name="Key">子表在记录数据中的键，camelCase（如 <c>lines</c>），不能与表头预置字段重名，也不能是 <c>id</c> / <c>ext</c>。</param>
/// <param name="ObjectCode">行对象的业务对象代码（须是本模块已登记的另一个业务对象），如 <c>basedata.bom_line</c>。</param>
/// <param name="TitleKey">子表标题资源键，如 <c>ui.basedata.bom.tab.lines</c>。</param>
public sealed record DetailDefinition(string Key, string ObjectCode, string TitleKey)
{
    /// <summary>最少行数。</summary>
    public int? MinRows { get; init; }

    /// <summary>最多行数；省略即不限。</summary>
    public int? MaxRows { get; init; }

    /// <summary>
    /// 选择器子表的选择列（契约 §4.4，1.2，ADR 0064）：多选引用用只有一个引用列的子表表达，表单渲染为多选控件。
    /// 行对象必须只有这一个预置引用列，且不开放自定义字段（<see cref="BusinessObjectDefinition.CustomFieldsEnabled"/> 为 false）。省略即普通表格。
    /// </summary>
    public string? PickerColumn { get; init; }
}

/// <summary>
/// 预置字段声明（契约 §3.2 <c>source = system</c>）。键为 camelCase，同时是值路径；显示名资源键由
/// <see cref="BusinessObjectDefinition.FieldLabelKey"/> 派生，不单独声明。
/// </summary>
/// <param name="Key">字段键，camelCase，如 <c>code</c>、<c>unitName</c>。</param>
/// <param name="Type">字段类型。<c>reference</c> 须同时给出 <see cref="Reference"/>；<c>attachment</c> / <c>formula</c> 暂不支持（BE-110）。</param>
public sealed record SystemFieldDefinition(string Key, Schemas.FieldType Type)
{
    /// <summary>选项，<c>select</c> / <c>multiSelect</c> 必有；预置枚举的显示名用 <c>enum.*</c> 资源键。</summary>
    public IReadOnlyList<Schemas.FieldOption>? Options { get; init; }

    /// <summary>小数位数 0–6，仅 <c>decimal</c>。</summary>
    public int? Scale { get; init; }

    /// <summary>校验规则（契约 §4.3）。</summary>
    public Schemas.FieldRules? Rules { get; init; }

    /// <summary>数量按计量单位舍入（契约 §3.5），仅 <c>decimal</c>：随所选引用记录的单位（<c>unitFrom</c>），或固定精度。服务端保存时以 <c>QuantityRounding</c> 为准。</summary>
    public Schemas.QuantityOptions? Quantity { get; init; }

    /// <summary>引用配置，<c>reference</c> 必有、其他类型不得有：被引用对象与候选项查询接口（契约 §3.4）。</summary>
    public Schemas.ReferenceOptions? Reference { get; init; }

    /// <summary>必填。</summary>
    public bool Required { get; init; }

    /// <summary>
    /// 值必然非空（领域层保证非 null、非空白），但表单里不标必填的预置字段（如编码规则可自动生成的编码）。
    /// 列表按它排序时不必为空值调整顺序，可由索引直接提供顺序（ADR 0093）。
    /// </summary>
    public bool NeverEmpty { get; init; }

    /// <summary>由系统维护的只读字段（如 BOM 状态、明细行号）：任何模式下表单里都只读，提交时值必须为空或与库中相同（契约 §6.2），值由服务端写入。</summary>
    public bool ReadOnly { get; init; }

    /// <summary>创建后不可修改（如物料编码）：编辑表单中只读，保存时值与库中不同返回 <c>perm.field.readonly</c>（ADR 0014）。</summary>
    public bool Immutable { get; init; }

    /// <summary>新建表单的内置默认值，类型同字段值（如状态默认「启用」）；租户设计的表单布局里同一字段的默认值优先。只影响表单下发，服务端不因此补值。</summary>
    public System.Text.Json.JsonElement? DefaultValue { get; init; }

    /// <summary>可在列表筛选。</summary>
    public bool Filterable { get; init; }

    /// <summary>可在列表显示。</summary>
    public bool ListVisible { get; init; } = true;

    /// <summary>可导入导出。</summary>
    public bool Exportable { get; init; } = true;
}

/// <summary>租户开通上下文。</summary>
/// <param name="TenantId">新开通的租户。</param>
/// <param name="Services">本次开通作用域内的服务；其中的 <c>ITenantContext</c> 已设定为新租户。</param>
/// <param name="AdminPhone">租户管理员的手机号（开通时填写）；基础资料据此创建唯一的租户管理员用户。</param>
public sealed record TenantProvisionContext(Guid TenantId, IServiceProvider Services, string AdminPhone);
