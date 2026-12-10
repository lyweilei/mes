using System.Reflection;

namespace TenantIsolation.Tests.Framework;

/// <summary>收集本程序集中所有 <see cref="TenantIsolationSpec"/> 子类声明的用例。</summary>
public static class CrossTenantCatalog
{
    private static readonly Lazy<IReadOnlyDictionary<string, CrossTenantCase>> _cases = new(Load);

    public static IReadOnlyDictionary<string, CrossTenantCase> Cases => _cases.Value;

    /// <summary>供 <c>[MemberData]</c> 使用的用例标识。</summary>
    public static TheoryData<string> CaseIds()
    {
        var data = new TheoryData<string>();
        foreach (var id in Cases.Keys.Order(StringComparer.Ordinal))
        {
            data.Add(id);
        }

        return data;
    }

    private static Dictionary<string, CrossTenantCase> Load()
    {
        var specTypes = typeof(CrossTenantCatalog).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsSubclassOf(typeof(TenantIsolationSpec)));

        var result = new Dictionary<string, CrossTenantCase>(StringComparer.Ordinal);
        foreach (var type in specTypes)
        {
            var spec = (TenantIsolationSpec)(Activator.CreateInstance(type)
                ?? throw new InvalidOperationException($"{type.FullName} 必须有公开的无参构造函数。"));
            foreach (var testCase in spec.Cases)
            {
                if (!result.TryAdd(testCase.Id, testCase))
                {
                    throw new InvalidOperationException($"跨租户用例重复：{testCase.Id}（{type.FullName}）。同一接口的多个用例请用 description 区分。");
                }
            }
        }

        return result;
    }
}
