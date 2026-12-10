namespace Platform.Kernel.Schemas;

/// <summary>Schema 契约的格式版本（docs/contracts/schema-contract.md §2）。</summary>
public static class SchemaContract
{
    /// <summary>当前契约版本，后端产出的 Schema 一律使用它。</summary>
    public const string Version = "1.0";

    /// <summary>当前支持的主版本。</summary>
    public const int MajorVersion = 1;

    /// <summary>每页条数上限（docs/standards/01 §6）。</summary>
    public const int MaxPageSize = 200;

    /// <summary>默认每页条数（docs/standards/01 §6）。</summary>
    public const int DefaultPageSize = 20;

    /// <summary><c>in</c> / <c>notIn</c> 一次最多的取值个数。</summary>
    public const int MaxInValues = 200;

    /// <summary>判断契约版本是否受支持：格式为「主.次」，且主版本与当前一致。</summary>
    public static bool IsSupported(string? schemaVersion)
    {
        if (schemaVersion is null)
        {
            return false;
        }

        var parts = schemaVersion.Split('.');
        return parts.Length == 2
            && parts.All(part => part.Length > 0 && part.All(char.IsAsciiDigit))
            && int.TryParse(parts[0], out var major)
            && major == MajorVersion;
    }
}
