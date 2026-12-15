using System.Collections.Concurrent;
using System.Linq.Expressions;
using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Formulas;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Formula;

/// <summary>公式引擎的装配（BE-202）。</summary>
public static class FormulaExtensions
{
    /// <summary>注册 <see cref="IFormulaEngine"/>（单例，编译结果在进程内缓存）；宿主调用一次。</summary>
    public static IServiceCollection AddKernelFormula(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IFormulaEngine, FormulaEngine>();
        return services;
    }
}

internal sealed record CompiledFormula(Func<FormulaContext, object?> Run, FormulaType Type, IReadOnlyList<string> References);

/// <summary>容量有限的并发缓存：满了整体清空重来（公式数量级有限，不值得做 LRU）。</summary>
internal sealed class BoundedCache<TValue>(int capacity)
    where TValue : class
{
    private readonly ConcurrentDictionary<string, TValue> _items = new(StringComparer.Ordinal);

    public int Count => _items.Count;

    public TValue GetOrAdd(string key, Func<string, TValue> factory)
    {
        if (_items.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var created = factory(key); // 失败（抛异常）不缓存
        if (_items.Count >= capacity)
        {
            _items.Clear();
        }

        return _items.GetOrAdd(key, created);
    }
}

internal sealed class FormulaEngine(TimeProvider time) : IFormulaEngine
{
    private static readonly FormulaFunctionInfo[] _functions =
    [
        new("ABS", "ABS(number)"),
        new("AND", "AND(condition, ...)"),
        new("CEILING", "CEILING(number)"),
        new("COALESCE", "COALESCE(value, value, ...)"),
        new("CONCAT", "CONCAT(value, ...)"),
        new("DATE", "DATE(year, month, day)"),
        new("DATEADD", "DATEADD(date, amount, \"day\")"),
        new("DATEDIFF", "DATEDIFF(start, end, \"day\")"),
        new("DAY", "DAY(date)"),
        new("FLOOR", "FLOOR(number)"),
        new("IF", "IF(condition, then, else)"),
        new("ISNULL", "ISNULL(value)"),
        new("LEFT", "LEFT(text, count)"),
        new("LEN", "LEN(text)"),
        new("LOWER", "LOWER(text)"),
        new("MAX", "MAX(number, ...)"),
        new("MIN", "MIN(number, ...)"),
        new("MONTH", "MONTH(date)"),
        new("NOT", "NOT(condition)"),
        new("NOW", "NOW()"),
        new("OR", "OR(condition, ...)"),
        new("RIGHT", "RIGHT(text, count)"),
        new("ROUND", "ROUND(number, scale)"),
        new("ROUNDDOWN", "ROUNDDOWN(number, scale)"),
        new("ROUNDUP", "ROUNDUP(number, scale)"),
        new("TODAY", "TODAY()"),
        new("TRIM", "TRIM(text)"),
        new("UPPER", "UPPER(text)"),
        new("YEAR", "YEAR(date)"),
    ];

    private readonly BoundedCache<ParsedFormula> _parsed = new(1024);
    private readonly BoundedCache<CompiledFormula> _compiled = new(2048);

    public IReadOnlyList<FormulaFunctionInfo> Functions => _functions;

    internal int CompiledCount => _compiled.Count;

    public Result<FormulaCheckResult> Check(string expression, FormulaSchema schema, FieldType resultType)
    {
        try
        {
            var compiled = Compile(expression, schema, resultType);
            return new FormulaCheckResult(compiled.Type, compiled.References);
        }
        catch (FormulaCompileException exception)
        {
            return exception.Error;
        }
    }

    public Result<FormulaValue> Evaluate(string expression, FormulaSchema schema, FieldType resultType, IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        try
        {
            return Result.Ok(new FormulaValue(Compile(expression, schema, resultType).Run(new FormulaContext(values, time))));
        }
        catch (FormulaCompileException exception)
        {
            return exception.Error;
        }
        catch (FormulaEvaluationException exception)
        {
            return new AppError(exception.Code, detail: exception.Message);
        }
        catch (Exception exception) when (exception is OverflowException or ArgumentException or InvalidOperationException)
        {
            return new AppError(FormulaErrors.EvaluationFailed, detail: "数值溢出或超出允许范围");
        }
    }

    private CompiledFormula Compile(string expression, FormulaSchema schema, FieldType resultType)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(schema);

        var parsed = _parsed.GetOrAdd(expression, Parser.Parse);

        // 编译结果只取决于：公式文本、结果类型、所引用字段的类型；换租户的自定义字段不会串（同键同类型即同一份编译结果，且结果不含任何数据）
        var signature = string.Join(',', parsed.References.Select(key => schema.TryGetType(key, out var type) ? ((int)type).ToString(System.Globalization.CultureInfo.InvariantCulture) : "?"));
        var key = $"{(int)resultType}|{signature}|{expression}";
        return _compiled.GetOrAdd(key, _ => Build(parsed, schema, resultType));
    }

    private static CompiledFormula Build(ParsedFormula parsed, FormulaSchema schema, FieldType resultType)
    {
        var bound = new Binder(schema).Bind(parsed.Root);

        var expected = resultType is FieldType.Text or FieldType.Integer or FieldType.Decimal or FieldType.Date or FieldType.DateTime or FieldType.Switch
            ? FormulaTypes.FromFieldType(resultType)
            : null;
        if (expected != bound.Type)
        {
            throw new FormulaCompileException(new AppError(
                FormulaErrors.TypeMismatch,
                detail: $"公式结果为 {bound.Type}，字段类型为 {resultType}"));
        }

        var body = resultType == FieldType.Integer
            ? Expression.Call(typeof(FormulaRuntime).GetMethod(nameof(FormulaRuntime.ToInteger))!, bound.Expression)
            : bound.Expression;
        var lambda = Expression.Lambda<Func<FormulaContext, object?>>(Expression.Convert(body, typeof(object)), Binder.Context);
        return new CompiledFormula(lambda.Compile(), bound.Type, parsed.References);
    }
}
