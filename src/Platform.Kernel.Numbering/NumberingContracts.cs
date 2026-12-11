namespace Platform.Kernel.Numbering;

/// <summary>可配置编码规则的对象及其当前生效的规则。</summary>
public sealed record NumberingObjectDto
{
    public required string ObjectCode { get; init; }

    /// <summary>对象显示名资源键。</summary>
    public required string NameKey { get; init; }

    /// <summary>对象声明的分类键；分类段只能引用这些。显示名资源键 <c>numbering.{objectCode}.category.{键}</c>。</summary>
    public required IReadOnlyList<string> CategoryKeys { get; init; }

    /// <summary>编码方式：<c>auto</c> / <c>manual</c> / <c>auto_editable</c>。</summary>
    public required string Mode { get; init; }

    public required IReadOnlyList<SegmentDto> Segments { get; init; }

    /// <summary>租户是否保存过规则（否则展示的是对象的默认规则）。</summary>
    public required bool IsConfigured { get; init; }

    /// <summary>规则版本，修改已保存的规则时带回；未保存过为空。</summary>
    public long? Version { get; init; }
}

/// <summary>保存编码规则。规则修改只影响之后新建的单据。</summary>
public sealed record SaveNumberingRuleRequest
{
    public string? Mode { get; init; }

    public IReadOnlyList<SegmentDto>? Segments { get; init; }

    /// <summary>已保存过的规则必填（乐观并发）。</summary>
    public long? Version { get; init; }
}

/// <summary>预览：用给定的规则（可以是尚未保存的草稿）演示下一个编码，不占号。</summary>
public sealed record PreviewNumberingRequest
{
    public IReadOnlyList<SegmentDto>? Segments { get; init; }

    /// <summary>分类键 → 分类值。</summary>
    public IReadOnlyDictionary<string, string>? Categories { get; init; }

    /// <summary>业务日期（yyyy-MM-dd），默认今天（北京时间）。</summary>
    public DateOnly? Date { get; init; }
}

public sealed record NumberingPreviewDto
{
    /// <summary>下一个将生成的编码。</summary>
    public required string Code { get; init; }
}
