using Platform.Kernel.Schemas;

namespace Platform.Kernel.Printing;

/// <summary>可打印的业务对象（打印模板设置页的对象列表）。显示名资源键 <c>ui.{code}.title</c>。</summary>
public sealed record PrintObjectDto
{
    public required string Code { get; init; }

    /// <summary>打印所需的功能权限；为空登录即可。</summary>
    public string? PrintPermission { get; init; }

    public required IReadOnlyList<PrintDetailDto> Details { get; init; }
}

public sealed record PrintDetailDto
{
    public required string Key { get; init; }

    public string? ObjectCode { get; init; }
}

/// <summary>设计器可选的字段：表头字段与各明细表的列。</summary>
public sealed record PrintFieldsDto
{
    public required string ObjectCode { get; init; }

    public required IReadOnlyList<PrintFieldDto> Fields { get; init; }

    public required IReadOnlyList<PrintDetailFieldsDto> Details { get; init; }

    /// <summary>系统变量（系统日期、登录用户、工厂信息、页码），由内核注入，不由业务模块提供。</summary>
    public IReadOnlyList<PrintFieldDto> SystemVariables { get; init; } = [];

    /// <summary>多图模式下每条数据最多展开的张数（平台配置）。</summary>
    public int MaxImagesPerRecord { get; init; }
}

public sealed record PrintDetailFieldsDto
{
    public required string Key { get; init; }

    public required IReadOnlyList<PrintFieldDto> Fields { get; init; }
}

public sealed record PrintFieldDto
{
    /// <summary>字段键，可用在 <c>{{键}}</c> 占位符与字段元素里。</summary>
    public required string Key { get; init; }

    public required FieldType Type { get; init; }

    /// <summary>名称资源键（预置字段）。</summary>
    public string? LabelKey { get; init; }

    /// <summary>名称文本（自定义字段）。</summary>
    public string? Label { get; init; }

    /// <summary>引用字段指向的业务对象代码。</summary>
    public string? ReferenceObject { get; init; }

    /// <summary>引用字段展开的被引用对象字段（至多 2 层）；键是完整路径，如 <c>materialId.name</c>。</summary>
    public IReadOnlyList<PrintFieldDto>? Children { get; init; }
}

/// <summary>打印模板列表项（打印时选模板）。</summary>
public sealed record PrintTemplateSummaryDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required bool IsDefault { get; init; }

    /// <summary>系统模板：模块预置，不可编辑、不可删除，只能复制。</summary>
    public required bool IsSystem { get; init; }

    /// <summary>旧版模板且无法自动转换：设计器提示「旧版模板，需重新设计」，打印仍按原样渲染。</summary>
    public required bool IsLegacy { get; init; }

    public required uint Version { get; init; }
}

/// <summary>打印模板。</summary>
public sealed record PrintTemplateDto
{
    public required Guid Id { get; init; }

    public required string ObjectCode { get; init; }

    public required string Name { get; init; }

    public required bool IsDefault { get; init; }

    public required bool IsSystem { get; init; }

    /// <summary>旧版模板且无法转换为 v2：<see cref="Layout"/> 为空，需在设计器里重新设计后保存。</summary>
    public required bool IsLegacy { get; init; }

    /// <summary>版面（v2）；旧版模板自动升级后给出，无法升级时为空。</summary>
    public PrintLayoutV2? Layout { get; init; }

    /// <summary>读取时的版本，修改时原样带回，不一致返回 409。</summary>
    public required uint Version { get; init; }
}

/// <summary>新增 / 修改打印模板。</summary>
public sealed record SavePrintTemplateRequest
{
    /// <summary>修改时必填：读取时得到的版本。</summary>
    public uint? Version { get; init; }

    /// <summary>名称，至多 50 字，对象内不重名。</summary>
    public string? Name { get; init; }

    /// <summary>设为默认模板；同对象原来的默认模板随之取消。省略为否。</summary>
    public bool? IsDefault { get; init; }

    public PrintLayoutV2? Layout { get; init; }
}

/// <summary>复制模板：新名称省略时用「原名称 副本」（重名自动加序号）。</summary>
public sealed record CopyPrintTemplateRequest
{
    public string? Name { get; init; }
}

/// <summary>模板的导出 / 导入内容（JSON，只含设计）：不含附件引用，导入后上传图片需重新设置。</summary>
public sealed record PrintTemplateFileDto
{
    /// <summary>文件格式版本，目前为 1。</summary>
    public int Format { get; init; } = 1;

    public string? ObjectCode { get; init; }

    public string? Name { get; init; }

    public PrintLayoutV2? Layout { get; init; }
}

/// <summary>打印一批记录。</summary>
public sealed record RenderPrintRequest
{
    public string? ObjectCode { get; init; }

    /// <summary>模板；省略用对象的默认模板（没有默认则用最早创建的一套）。</summary>
    public Guid? TemplateId { get; init; }

    /// <summary>要打印的记录，按此顺序输出，每条从新的一页开始；不能重复。</summary>
    public IReadOnlyList<Guid>? Ids { get; init; }
}

/// <summary>预览一份（未保存的）版面：给出记录 ID 就用真实数据，省略则用示例数据（每个字段显示成 <c>[字段键]</c>）。</summary>
public sealed record PreviewPrintRequest
{
    public PrintLayoutV2? Layout { get; init; }

    public Guid? RecordId { get; init; }

    /// <summary>示例数据（前端按字段类型生成）：字段键 → 显示值；没给的字段显示成 <c>[字段键]</c>。给了记录 ID 时忽略。</summary>
    public IReadOnlyDictionary<string, string?>? SampleValues { get; init; }

    /// <summary>明细表示例行：明细键 → 行（列键 → 显示值）；没给时每个明细表生成三行 <c>[列键]</c>。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>>? SampleDetails { get; init; }
}

/// <summary>提交后台打印任务的结果。</summary>
public sealed record PrintJobDto
{
    /// <summary>任务中心里的任务 ID，完成后在任务中心下载 PDF。</summary>
    public required Guid TaskId { get; init; }
}
