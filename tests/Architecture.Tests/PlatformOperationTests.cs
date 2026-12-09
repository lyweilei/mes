using System.Reflection;
using Platform.Kernel;

namespace Architecture.Tests;

/// <summary>
/// <c>SystemDbContext</c>（BYPASSRLS）只能注入到标注 <see cref="PlatformOperationAttribute"/> 的类（docs/standards/01 §5 T4）。
/// 在 BE-004 引入 <c>SystemDbContext</c> 之前本测试不会命中任何类型。
/// </summary>
public class PlatformOperationTests
{
    private const string SystemDbContextName = "SystemDbContext";

    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void SystemDbContextConsumers_AreMarkedAsPlatformOperation()
    {
        var violations = SolutionLayout.AllSourceAssemblies()
            .SelectMany(GetLoadableTypes)
            .Where(type => type.Name != SystemDbContextName && UsesSystemDbContext(type))
            .Where(type => !IsPlatformOperation(type))
            .Select(type => type.FullName)
            .ToList();

        violations.ShouldBeEmpty($"注入或持有 {SystemDbContextName} 的类必须标注 [PlatformOperation]");
    }

    private static bool IsPlatformOperation(Type type)
    {
        // 编译器生成的嵌套类型（lambda 闭包、异步状态机）随外层类型判断
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (current.GetCustomAttribute<PlatformOperationAttribute>() is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool UsesSystemDbContext(Type type) =>
        type.GetConstructors(AllMembers).SelectMany(constructor => constructor.GetParameters()).Any(parameter => IsSystemDbContext(parameter.ParameterType))
        || type.GetFields(AllMembers).Any(field => IsSystemDbContext(field.FieldType))
        || type.GetProperties(AllMembers).Any(property => IsSystemDbContext(property.PropertyType));

    private static bool IsSystemDbContext(Type type) =>
        type.Name == SystemDbContextName
        || (type.IsGenericType && type.GetGenericArguments().Any(IsSystemDbContext));

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }
}
