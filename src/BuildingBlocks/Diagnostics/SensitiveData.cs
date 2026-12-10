using System.Text.RegularExpressions;

namespace BuildingBlocks.Diagnostics;

/// <summary>
/// 敏感信息脱敏（docs/standards/01 §7「日志」）：确需记录手机号时用 <see cref="MaskPhone"/>，形如 <c>138****5678</c>。
/// 日志管道另有兜底：所有日志属性中的手机号都会被 <see cref="MaskPhones"/> 处理。
/// </summary>
public static partial class SensitiveData
{
    /// <summary>把一个手机号脱敏为前 3 后 4：<c>13812345678</c> → <c>138****5678</c>。不是手机号格式时整体打码。</summary>
    public static string MaskPhone(string? phone)
    {
        if (string.IsNullOrEmpty(phone))
        {
            return string.Empty;
        }

        var masked = MaskPhones(phone);
        return masked != phone ? masked : new string('*', Math.Min(phone.Length, 11));
    }

    /// <summary>把文本中出现的中国大陆手机号（可带 86 / +86 前缀）全部脱敏，其余内容不变。</summary>
    public static string MaskPhones(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length < 11 ? text : PhonePattern().Replace(text, "$1****$2");
    }

    /// <summary>11 位手机号，前后不能紧挨数字，避免误伤更长的数字串。</summary>
    [GeneratedRegex(@"(?<!\d)((?:\+?86)?1[3-9]\d)\d{4}(\d{4})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();
}
