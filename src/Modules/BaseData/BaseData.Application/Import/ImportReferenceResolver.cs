using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.MaterialCategories;
using BaseData.Contracts.Materials;
using BaseData.Contracts.Units;
using BuildingBlocks.Errors;
using Platform.Kernel.Importing;
using Platform.Kernel.Metadata;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Import;

/// <summary>导入处理器共用：把 <see cref="ImportRecord"/> 里的引用文本解析成 ID，结果在处理器（每个任务一个实例）内缓存，避免万行文件逐行查库。</summary>
internal sealed class ImportReferenceResolver(IImportLookup lookup, IObjectFieldProvider fieldProvider)
{
    private readonly Dictionary<string, IReadOnlyList<Guid>> _unitCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<Guid>> _categoryCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<Guid>> _departmentCache = new(StringComparer.Ordinal);

    private static readonly char[] _listSeparators = ['、', ',', '，', ';', '；', '\n'];
    private readonly Dictionary<string, Guid?> _materialCache = new(StringComparer.Ordinal);

    public Task<Result<Guid>> ResolveUnitAsync(string field, string text, CancellationToken cancellationToken) =>
        ResolveUniqueAsync(field, text, _unitCache, lookup.FindUnitsAsync, cancellationToken);

    public Task<Result<Guid>> ResolveCategoryAsync(string field, string text, CancellationToken cancellationToken) =>
        ResolveUniqueAsync(field, text, _categoryCache, lookup.FindCategoriesAsync, cancellationToken);

    /// <summary>多个部门（用 <c>、</c> <c>,</c> <c>;</c> 或换行分隔，编码或名称）；重复的只取一次。任何一个找不到或重名，整列按引用无效处理。</summary>
    public async Task<Result<IReadOnlyList<Guid>>> ResolveDepartmentsAsync(string field, string text, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        foreach (var item in text.Split(_listSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var resolved = await ResolveUniqueAsync(field, item, _departmentCache, lookup.FindDepartmentsAsync, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            if (!ids.Contains(resolved.Value))
            {
                ids.Add(resolved.Value);
            }
        }

        return ids;
    }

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

    /// <summary>
    /// 自定义引用字段（<c>ext.{编码}</c>）：按字段配置的目标对象解析（物料按编码，单位 / 物料分类按编码或名称）并合并进 <c>ext</c> 值。
    /// 目标对象不是这三类时按引用无效报错，而不是静默丢弃文件里的值。<paramref name="errorPrefix"/> 用于明细行的错误字段路径（<c>{子表键}.</c>）。
    /// </summary>
    public async Task<Result<Dictionary<string, JsonElement>>> ApplyExtReferencesAsync(
        string objectCode,
        IReadOnlyDictionary<string, JsonElement> values,
        IReadOnlyDictionary<string, string> references,
        string errorPrefix,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, JsonElement>(values, StringComparer.Ordinal);
        var pending = references.Where(pair => pair.Key.StartsWith("ext.", StringComparison.Ordinal)).ToList();
        if (pending.Count == 0)
        {
            return result;
        }

        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        var ext = result.TryGetValue(ExtensionValues.ValuesKey, out var current) && current.ValueKind == JsonValueKind.Object
            ? (JsonObject)JsonNode.Parse(current.GetRawText())!
            : [];
        var errors = new List<FieldError>();
        foreach (var (key, text) in pending)
        {
            var target = fields?.Fields.FirstOrDefault(field => field.Key == key)?.Reference?.ObjectCode;
            Guid? id = null;
            if (target == MaterialObject.Code)
            {
                id = (await ResolveMaterialsAsync([text], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(text.Trim());
            }
            else if (target == UnitObject.Code)
            {
                var unit = await ResolveUnitAsync(key, text, cancellationToken).ConfigureAwait(false);
                id = unit.IsSuccess ? unit.Value : null;
            }
            else if (target == MaterialCategoryObject.Code)
            {
                var category = await ResolveCategoryAsync(key, text, cancellationToken).ConfigureAwait(false);
                id = category.IsSuccess ? category.Value : null;
            }

            if (id is { } resolved)
            {
                ext[key["ext.".Length..]] = resolved.ToString();
            }
            else
            {
                errors.Add(FieldError.Validation(errorPrefix + key, "validation.reference_invalid"));
            }
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        result[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ext);
        return result;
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
