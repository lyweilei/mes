using System.Security.Cryptography;
using System.Text;

namespace Platform.Identity.Sms;

/// <summary>
/// 验证码的生成与摘要。库里只存 SHA-256(记录 ID ‖ 验证码)，不存明文：运维只读账号、备份都看不到可用的验证码。
/// 以记录 ID 加盐，同一验证码在不同记录上的摘要不同。
/// </summary>
/// <remarks>6 位数字只有 10⁶ 种，摘要挡不住离线穷举；它防的是「顺手看到」，安全性靠 5 分钟有效期与 5 次尝试上限。</remarks>
internal static class SmsCodeHasher
{
    /// <summary>验证码位数（PRD F-A01 规则 2）。</summary>
    public const int CodeLength = 6;

    /// <summary>生成 6 位数字验证码（密码学随机数，保留前导零）。</summary>
    public static string Generate() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    public static byte[] Hash(Guid verificationId, string code)
    {
        ArgumentNullException.ThrowIfNull(code);

        var buffer = new byte[16 + Encoding.UTF8.GetByteCount(code)];
        verificationId.TryWriteBytes(buffer);
        Encoding.UTF8.GetBytes(code, buffer.AsSpan(16));
        return SHA256.HashData(buffer);
    }

    /// <summary>定长时间比较，不因前缀匹配长度泄露信息。</summary>
    public static bool Matches(Guid verificationId, string code, byte[] expectedHash) =>
        CryptographicOperations.FixedTimeEquals(Hash(verificationId, code), expectedHash);
}
