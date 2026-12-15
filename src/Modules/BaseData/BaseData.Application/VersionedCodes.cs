namespace BaseData.Application;

/// <summary>带版本的单据（BOM、工艺路线）在手工编码方式下为新版本取编码的规则。</summary>
public static class VersionedCodes
{
    /// <summary>
    /// 「基础编码-版本号」。来源编码若已以「-来源版本号」结尾先去掉，避免逐版本越拼越长；
    /// 超过 <paramref name="maxLength"/> 时截短基础编码（版本号唯一，所以编码仍是唯一的）。
    /// </summary>
    public static string Compose(string sourceCode, string sourceVersionNo, string versionNo, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(sourceVersionNo);
        ArgumentNullException.ThrowIfNull(versionNo);

        var suffix = "-" + versionNo;
        var previous = "-" + sourceVersionNo;
        var baseCode = sourceCode.Length > previous.Length && sourceCode.EndsWith(previous, StringComparison.Ordinal)
            ? sourceCode[..^previous.Length]
            : sourceCode;
        var room = maxLength - suffix.Length;
        if (baseCode.Length > room)
        {
            baseCode = baseCode[..Math.Max(room, 0)];
            if (baseCode.Length > 0 && char.IsHighSurrogate(baseCode[^1]))
            {
                baseCode = baseCode[..^1];
            }
        }

        return baseCode + suffix;
    }
}
