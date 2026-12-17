using Platform.Kernel.Importing;
using Platform.Kernel.Modularity;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>全部模块声明的可导入对象。启动时由模块目录收集（声明已由目录校验）。</summary>
internal sealed class ImportCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, ImportObjectDefinition> _items = modules.Modules
        .SelectMany(module => module.ImportObjects)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public IReadOnlyList<ImportObjectDefinition> All => [.. _items.Values.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)];

    public ImportObjectDefinition? Find(string? objectCode) => objectCode is not null && _items.TryGetValue(objectCode, out var item) ? item : null;
}
