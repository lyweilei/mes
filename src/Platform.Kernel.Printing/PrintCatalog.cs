using Platform.Kernel.Modularity;

namespace Platform.Kernel.Printing;

/// <summary>全部模块声明的可打印对象。启动时由模块目录收集（声明已由目录校验）。</summary>
internal sealed class PrintCatalog(AppModuleCatalog modules)
{
    private readonly Dictionary<string, PrintObjectDefinition> _items = modules.Modules
        .SelectMany(module => module.PrintObjects)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public IReadOnlyList<PrintObjectDefinition> All => [.. _items.Values.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)];

    public PrintObjectDefinition? Find(string? objectCode) => objectCode is not null && _items.TryGetValue(objectCode, out var item) ? item : null;
}
