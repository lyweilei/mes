using BuildingBlocks.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Observability;

/// <summary>
/// 日志兜底脱敏（docs/standards/01 §7）：把日志事件所有属性（含嵌套的结构、数组、字典）中的中国大陆手机号替换为
/// <c>138****5678</c>。消息由属性渲染，因此渲染后的消息同样已脱敏。
/// </summary>
/// <remarks>
/// 兜底而非许可：代码仍不得主动记录手机号。消息模板中的字面文本与异常消息不在处理范围内——
/// 前者由「禁止字符串拼接日志」保证，后者不应包含用户输入。
/// </remarks>
internal sealed class PhoneMaskingEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        List<LogEventProperty>? changed = null;
        foreach (var (name, value) in logEvent.Properties)
        {
            var masked = Mask(value);
            if (!ReferenceEquals(masked, value))
            {
                (changed ??= []).Add(new LogEventProperty(name, masked));
            }
        }

        if (changed is null)
        {
            return;
        }

        foreach (var property in changed)
        {
            logEvent.AddOrUpdateProperty(property);
        }
    }

    /// <summary>返回脱敏后的值；没有变化时返回原对象（便于判断是否需要替换）。</summary>
    internal static LogEventPropertyValue Mask(LogEventPropertyValue value) => value switch
    {
        ScalarValue { Value: string text } => SensitiveData.MaskPhones(text) is var masked && masked != text ? new ScalarValue(masked) : value,
        SequenceValue sequence => MaskSequence(sequence),
        StructureValue structure => MaskStructure(structure),
        DictionaryValue dictionary => MaskDictionary(dictionary),
        _ => value,
    };

    private static SequenceValue MaskSequence(SequenceValue sequence)
    {
        var elements = sequence.Elements.Select(Mask).ToList();
        return elements.Where((element, index) => !ReferenceEquals(element, sequence.Elements[index])).Any()
            ? new SequenceValue(elements)
            : sequence;
    }

    private static StructureValue MaskStructure(StructureValue structure)
    {
        var properties = structure.Properties.Select(property => new { property, masked = Mask(property.Value) }).ToList();
        return properties.Any(item => !ReferenceEquals(item.masked, item.property.Value))
            ? new StructureValue(properties.Select(item => new LogEventProperty(item.property.Name, item.masked)), structure.TypeTag)
            : structure;
    }

    private static DictionaryValue MaskDictionary(DictionaryValue dictionary)
    {
        var entries = dictionary.Elements
            .Select(entry => new { entry, key = (ScalarValue)Mask(entry.Key), value = Mask(entry.Value) })
            .ToList();
        return entries.Any(item => !ReferenceEquals(item.key, item.entry.Key) || !ReferenceEquals(item.value, item.entry.Value))
            ? new DictionaryValue(entries.Select(item => new KeyValuePair<ScalarValue, LogEventPropertyValue>(item.key, item.value)))
            : dictionary;
    }
}
