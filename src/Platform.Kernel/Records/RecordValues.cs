using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;

namespace Platform.Kernel.Records;

/// <summary>预置字段的取值类型：文本（含 <c>yyyy-MM-dd</c> 日期、选项值）为字符串，引用为 UUID 字符串，整数为 JSON 整数。</summary>
public enum RecordInputKind
{
    Text,
    Reference,
    WholeNumber,

    /// <summary>多个引用：UUID 字符串数组（<see cref="RecordValues.References"/>）。</summary>
    MultiReference,
}

/// <summary>预置字段声明：键与取值类型。</summary>
public sealed record RecordInputField(string Key, RecordInputKind Kind = RecordInputKind.Text);

/// <summary>
/// 提交的记录值（契约 §6）：文本为字符串或 <c>null</c>，引用为 UUID 字符串或 <c>null</c>，缺省为 <c>null</c>；
/// 类型不符记入 <see cref="Problem"/>（请求无效），由基类先于校验返回。
/// </summary>
public sealed class RecordValues
{
    private readonly IReadOnlyDictionary<string, JsonElement> _raw;

    internal RecordValues(IReadOnlyDictionary<string, JsonElement> raw, IReadOnlyList<RecordInputField> fields)
    {
        _raw = raw;
        foreach (var field in fields)
        {
            switch (field.Kind)
            {
                case RecordInputKind.Text:
                    _ = Text(field.Key);
                    break;
                case RecordInputKind.WholeNumber:
                    _ = WholeNumber(field.Key);
                    break;
                case RecordInputKind.MultiReference:
                    _ = References(field.Key);
                    break;
                default:
                    _ = Reference(field.Key);
                    break;
            }
        }
    }

    public AppError? Problem { get; private set; }

    /// <summary>请求里是否带了该字段（编辑时未带的字段保持原值）。</summary>
    public bool Has(string key) => _raw.ContainsKey(key);

    public string? Text(string key)
    {
        if (!_raw.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        Problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是字符串");
        return null;
    }

    /// <summary>整数字段：JSON 整数或 <c>null</c>；其他类型记入 <see cref="Problem"/>。取值范围由表单 Schema 规则校验。</summary>
    public int? WholeNumber(string key)
    {
        if (!_raw.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        Problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是整数");
        return null;
    }

    /// <summary>多引用字段：UUID 字符串数组或 <c>null</c>（缺省 / null 得到空列表）；形态不符记入 <see cref="Problem"/>。</summary>
    public IReadOnlyList<Guid> References(string key)
    {
        if (!_raw.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            Problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是 UUID 数组");
            return [];
        }

        var ids = new List<Guid>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id))
            {
                ids.Add(id);
            }
            else
            {
                Problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是 UUID 数组");
                return [];
            }
        }

        return ids;
    }

    public Guid? Reference(string key)
    {
        var text = Text(key);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (Guid.TryParse(text, out var id))
        {
            return id;
        }

        Problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是 UUID");
        return null;
    }
}

/// <summary>输出记录值：字段清单里没有的预置字段（被字段权限隐藏）不返回。</summary>
public sealed class RecordValueWriter
{
    private readonly Dictionary<string, JsonElement> _values;
    private readonly HashSet<string> _visible;

    internal RecordValueWriter(Dictionary<string, JsonElement> values, HashSet<string> visible)
    {
        _values = values;
        _visible = visible;
    }

    public void Add(string key, object? value)
    {
        if (_visible.Contains(key))
        {
            _values[key] = JsonSerializer.SerializeToElement(value);
        }
    }

    /// <summary>该字段对当前用户是否可见（需要据此决定是否查关联显示名时用）。</summary>
    public bool IsVisible(string key) => _visible.Contains(key);
}
