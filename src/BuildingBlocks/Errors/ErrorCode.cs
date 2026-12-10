using System.Text.RegularExpressions;

namespace BuildingBlocks.Errors;

/// <summary>
/// 错误码（docs/standards/04 §3）：<c>&lt;模块&gt;.&lt;对象或领域&gt;.&lt;错误名&gt;</c>，全小写，下划线分词。
/// 只在各模块的静态错误码类中声明（如 <c>BaseDataErrors.BomCircularReference</c>），业务代码不写字符串字面量（04 §6）。
/// </summary>
/// <remarks>错误码一旦发布只增不改。新增时同步 04 §5 的错误码表与前端资源文件 <c>error.&lt;code&gt;</c>，架构测试会检查。</remarks>
public sealed partial record ErrorCode
{
    public ErrorCode(string code, ErrorKind kind)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (!CodePattern().IsMatch(code))
        {
            throw new ArgumentException($"错误码 '{code}' 不符合 <模块>.<对象或领域>.<错误名> 格式（docs/standards/04 §3）。", nameof(code));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的错误类别。");
        }

        Code = code;
        Kind = kind;
    }

    /// <summary>错误码，前端分支依据。</summary>
    public string Code { get; }

    /// <summary>错误类别，决定 HTTP 状态码。</summary>
    public ErrorKind Kind { get; }

    /// <summary>资源键，固定为 <c>error.</c> + 错误码（04 §2）。</summary>
    public string MessageKey => "error." + Code;

    public override string ToString() => Code;

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$")]
    private static partial Regex CodePattern();
}
