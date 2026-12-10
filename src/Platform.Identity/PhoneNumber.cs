using System.Text.RegularExpressions;

namespace Platform.Identity;

/// <summary>中国大陆手机号：11 位数字、以 1 开头。登录账号只支持大陆手机号（PRD F-A01）。</summary>
internal static partial class PhoneNumber
{
    /// <summary>去掉首尾空白后校验；不合法返回 <see langword="null"/>。</summary>
    public static string? Normalize(string? input)
    {
        var trimmed = input?.Trim();
        return trimmed is not null && Pattern().IsMatch(trimmed) ? trimmed : null;
    }

    [GeneratedRegex("^1[0-9]{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
