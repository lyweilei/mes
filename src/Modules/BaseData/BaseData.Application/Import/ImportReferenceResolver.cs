using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Importing;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Import;

/// <summary>导入处理器共用：把 <see cref="ImportRecord"/> 里的引用文本解析成 ID，结果在处理器（每个任务一个实例）内缓存，避免万行文件逐行查库。</summary>
internal sealed class ImportReferenceResolver(IImportLookup lookup)
{
    private readonly Dictionary<string, IReadOnlyList<Guid>> _unitCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<Guid>> _categoryCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid?> _materialCache = new(StringComparer.Ordinal);

    public Task<Result<Guid>> ResolveUnitAsync(string field, string text, CancellationToken cancellationToken) =>
        ResolveUniqueAsync(field, text, _unitCache, lookup.FindUnitsAsync, cancellationToken);

    public Task<Result<Guid>> ResolveCategoryAsync(string field, string text, CancellationToken cancellationToken) =>
        ResolveUniqueAsync(field, text, _categoryCache, lookup.FindCategoriesAsync, cancellationToken);

    /// <summary>按编码解析物料；一次查出文本里尚未缓存的编码。</summary>
    public async Task<IReadOnlyDictionary<string, Guid?>> ResolveMaterialsAsync(IEnumerable<string> codes, CancellationToken cancellationToken)
    {
        var wanted = codes.Select(code => code.Trim()).Where(code => code.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var missing = wanted.Where(code => !_materialCache.ContainsKey(code)).ToList();
        if (missing.Count > 0)
        {
            var found = await lookup.FindMaterialsByCodeAsync(missing, cancellationToken).ConfigureAwait(false);
            foreach (var code in missing)
            {
                _materialCache[code] = found.TryGetValue(code, out var id) ? id : null;
            }
        }

        return wanted.ToDictionary(code => code, code => _materialCache[code], StringComparer.Ordinal);
    }

    /// <summary>复制字段值并写入解析后的 ID（引用字段在 <see cref="ImportRecord.Values"/> 里以 ID 字符串提交）。</summary>
    public static Dictionary<string, JsonElement> WithReference(IReadOnlyDictionary<string, JsonElement> values, string field, Guid id)
    {
        var copy = new Dictionary<string, JsonElement>(values, StringComparer.Ordinal)
        {
            [field] = JsonSerializer.SerializeToElement(id.ToString()),
        };
        return copy;
    }

    public static AppError Invalid(string field) => AppError.Validation(FieldError.Validation(field, "validation.reference_invalid"));

    private static async Task<Result<Guid>> ResolveUniqueAsync(
        string field,
        string text,
        Dictionary<string, IReadOnlyList<Guid>> cache,
        Func<string, CancellationToken, Task<IReadOnlyList<Guid>>> find,
        CancellationToken cancellationToken)
    {
        var key = text.Trim();
        if (!cache.TryGetValue(key, out var ids))
        {
            ids = await find(key, cancellationToken).ConfigureAwait(false);
            cache[key] = ids;
        }

        // 找不到或重名（无法判定是哪一条）都按引用无效处理，提示用户改用编码
        return ids.Count == 1 ? ids[0] : Invalid(field);
    }
}
