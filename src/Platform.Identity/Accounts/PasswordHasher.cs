using System.Security.Cryptography;
using BuildingBlocks.Errors;

namespace Platform.Identity.Accounts;

/// <summary>
/// 密码哈希（PBKDF2-SHA256，随机盐，格式 <c>v1.迭代次数.盐.哈希</c>，Base64）与强度规则。
/// 只存哈希；校验用固定时间比较。账号不存在时也跑一次 <see cref="Burn"/>，让「账号不存在」与「密码错误」耗时接近。
/// </summary>
internal static class PasswordHasher
{
    public const int MinLength = 8;
    public const int MaxLength = 64;

    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private static readonly string _dummy = Hash("dummy-Password-1");

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        if (stored is null)
        {
            Burn(password);
            return false;
        }

        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iterations))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>空转一次哈希校验，抹平耗时差异。</summary>
    public static void Burn(string password) => Verify(password, _dummy);

    /// <summary>强度规则：8~64 位，且同时含字母与数字。</summary>
    public static AppError? Validate(string? password, string field)
    {
        if (string.IsNullOrEmpty(password))
        {
            return AppError.Validation(FieldError.Validation(field, "validation.required"));
        }

        var strong = password.Length is >= MinLength and <= MaxLength && password.Any(char.IsLetter) && password.Any(char.IsDigit);
        return strong ? null : AppError.Validation(FieldError.Validation(field, "validation.password_weak"));
    }
}
