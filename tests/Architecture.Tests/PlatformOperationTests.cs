using System.Reflection;
using Platform.Kernel;

namespace Architecture.Tests;

/// <summary>
/// <c>SystemDbContext</c>（BYPASSRLS）只能注入到标注 <see cref="PlatformOperationAttribute"/> 的类（docs/standards/01 §5 T4）。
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
            .Where(type => !IsOrDerivesFromSystemDbContext(type) && UsesSystemDbContext(type))
            .Where(type => !IsPlatformOperation(type))
            .Select(type => type.FullName)
            .ToList();

        violations.ShouldBeEmpty($"注入或持有 {SystemDbContextName} 的类必须标注 [PlatformOperation]");
    }

    [Fact]
    public void SystemDbContext_ExistsInKernelData()
    {
        // 防止规则因改名而失效：上面的检查按名称识别 SystemDbContext
        SolutionLayout.LoadAssembly("Platform.Kernel.Data").GetTypes().ShouldContain(type => type.Name == SystemDbContextName);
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
        IsOrDerivesFromSystemDbContext(type)
        || (type.IsGenericType && type.GetGenericArguments().Any(IsSystemDbContext));

    private static bool IsOrDerivesFromSystemDbContext(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == SystemDbContextName)
            {
                return true;
            }
        }

        return false;
    }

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
