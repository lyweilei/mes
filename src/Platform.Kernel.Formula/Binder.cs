using System.Linq.Expressions;
using System.Reflection;
using Platform.Kernel.Formulas;
using Platform.Kernel.Quantities;

namespace Platform.Kernel.Formula;

internal readonly record struct Bound(Expression Expression, FormulaType Type);

/// <summary>
/// 类型检查并生成表达式树：每个节点的 CLR 类型固定为 <c>decimal?</c> / <c>string</c> / <c>bool?</c> / <c>DateOnly?</c> / <c>DateTimeOffset?</c>，
/// 运算都落到 <see cref="FormulaRuntime"/> 的静态方法，空值规则集中在那里。类型错误在这里（保存前）暴露，求值时不再做类型判断。
/// </summary>
internal sealed class Binder(FormulaSchema schema)
{
    public static readonly ParameterExpression Context = Expression.Parameter(typeof(FormulaContext), "context");

    private static readonly Dictionary<string, DateUnit> _units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["year"] = DateUnit.Year,
        ["month"] = DateUnit.Month,
        ["day"] = DateUnit.Day,
        ["hour"] = DateUnit.Hour,
        ["minute"] = DateUnit.Minute,
    };

    public static Type ClrType(FormulaType type) => type switch
    {
        FormulaType.Number => typeof(decimal?),
        FormulaType.Text => typeof(string),
        FormulaType.Boolean => typeof(bool?),
        FormulaType.Date => typeof(DateOnly?),
        _ => typeof(DateTimeOffset?),
    };

    public Bound Bind(Node node) => node switch
    {
        NumberNode number => new Bound(Expression.Constant(number.Value, typeof(decimal?)), FormulaType.Number),
        TextNode text => new Bound(Expression.Constant(text.Value, typeof(string)), FormulaType.Text),
        BooleanNode boolean => new Bound(Expression.Constant(boolean.Value, typeof(bool?)), FormulaType.Boolean),
        FieldNode field => BindField(field),
        UnaryNode unary => BindUnary(unary),
        BinaryNode binary => BindBinary(binary),
        CallNode call => BindCall(call),
        _ => throw new InvalidOperationException($"未知的语法节点 {node.GetType().Name}"),
    };

    private Bound BindField(FieldNode field)
    {
        if (!schema.TryGetType(field.Key, out var type))
        {
            throw FormulaCompileException.At(FormulaErrors.UnknownField, field, $"字段 [{field.Key}] 不存在或不能用于公式", ("field", field.Key));
        }

        var reader = type switch
        {
            FormulaType.Number => nameof(FormulaRuntime.ReadNumber),
            FormulaType.Text => nameof(FormulaRuntime.ReadText),
            FormulaType.Boolean => nameof(FormulaRuntime.ReadBoolean),
            FormulaType.Date => nameof(FormulaRuntime.ReadDate),
            _ => nameof(FormulaRuntime.ReadDateTime),
        };
        return new Bound(Invoke(reader, Context, Expression.Constant(field.Key)), type);
    }

    private Bound BindUnary(UnaryNode unary)
    {
        var operand = Expect(Bind(unary.Operand), FormulaType.Number, unary, $"“{unary.Operator}”只能用于数字");
        return unary.Operator == "-"
            ? new Bound(Invoke(nameof(FormulaRuntime.Negate), operand.Expression), FormulaType.Number)
            : operand;
    }

    private Bound BindBinary(BinaryNode binary)
    {
        var left = Bind(binary.Left);
        var right = Bind(binary.Right);

        switch (binary.Operator)
        {
            case "+" or "-" or "*" or "/" or "%":
                Expect(left, FormulaType.Number, binary, $"“{binary.Operator}”两侧都必须是数字");
                Expect(right, FormulaType.Number, binary, $"“{binary.Operator}”两侧都必须是数字");
                var method = binary.Operator switch
                {
                    "+" => nameof(FormulaRuntime.Add),
                    "-" => nameof(FormulaRuntime.Subtract),
                    "*" => nameof(FormulaRuntime.Multiply),
                    "/" => nameof(FormulaRuntime.Divide),
                    _ => nameof(FormulaRuntime.Modulo),
                };
                return new Bound(Invoke(method, left.Expression, right.Expression), FormulaType.Number);

            case "&":
                return new Bound(
                    Invoke(nameof(FormulaRuntime.Concat), Expression.NewArrayInit(typeof(string), ToText(left, binary), ToText(right, binary))),
                    FormulaType.Text);

            default:
                return BindComparison(binary, left, right);
        }
    }

    private static Bound BindComparison(BinaryNode binary, Bound left, Bound right)
    {
        if (left.Type != right.Type)
        {
            throw FormulaCompileException.At(FormulaErrors.TypeMismatch, binary, $"“{binary.Operator}”两侧的类型不同（{left.Type} 与 {right.Type}）");
        }

        var op = binary.Operator switch
        {
            "=" => CompareOp.Equal,
            "<>" => CompareOp.NotEqual,
            "<" => CompareOp.Less,
            "<=" => CompareOp.LessOrEqual,
            ">" => CompareOp.Greater,
            _ => CompareOp.GreaterOrEqual,
        };

        if (left.Type == FormulaType.Boolean && op is not (CompareOp.Equal or CompareOp.NotEqual))
        {
            throw FormulaCompileException.At(FormulaErrors.TypeMismatch, binary, "布尔值只能比较是否相等");
        }

        var opConstant = Expression.Constant(op);
        if (left.Type == FormulaType.Text)
        {
            return new Bound(Invoke(nameof(FormulaRuntime.CompareText), left.Expression, right.Expression, opConstant), FormulaType.Boolean);
        }

        var underlying = Nullable.GetUnderlyingType(left.Expression.Type)!; // 非文本类型的 CLR 类型都是 Nullable<T>
        var compare = typeof(FormulaRuntime).GetMethod(nameof(FormulaRuntime.Compare))!.MakeGenericMethod(underlying);
        return new Bound(Expression.Call(compare, left.Expression, right.Expression, opConstant), FormulaType.Boolean);
    }

    private Bound BindCall(CallNode call)
    {
        var arguments = call.Arguments;
        Bound[] Args(int min, int max = int.MaxValue)
        {
            if (arguments.Count < min || arguments.Count > max)
            {
                throw ArgumentError(call, min == max ? $"需要 {min} 个参数" : max == int.MaxValue ? $"至少需要 {min} 个参数" : $"需要 {min}～{max} 个参数");
            }

            return [.. arguments.Select(Bind)];
        }

        Bound Numbers(string method, int count)
        {
            var args = Args(count, count);
            ExpectAll(args, FormulaType.Number, call);
            return new Bound(Invoke(method, [.. args.Select(item => item.Expression)]), FormulaType.Number);
        }

        switch (call.Name)
        {
            case "ABS": return Numbers(nameof(FormulaRuntime.Abs), 1);
            case "FLOOR": return Numbers(nameof(FormulaRuntime.Floor), 1);
            case "CEILING": return Numbers(nameof(FormulaRuntime.Ceiling), 1);
            case "ROUND": return BindRound(call, RoundingRule.HalfUp, Args(2, 2));
            case "ROUNDUP": return BindRound(call, RoundingRule.Up, Args(2, 2));
            case "ROUNDDOWN": return BindRound(call, RoundingRule.Down, Args(2, 2));
            case "MIN" or "MAX":
                var numbers = Args(1);
                ExpectAll(numbers, FormulaType.Number, call);
                return new Bound(
                    Invoke(call.Name == "MIN" ? nameof(FormulaRuntime.Min) : nameof(FormulaRuntime.Max), Expression.NewArrayInit(typeof(decimal?), numbers.Select(item => item.Expression))),
                    FormulaType.Number);

            case "IF":
                var branches = Args(3, 3);
                Expect(branches[0], FormulaType.Boolean, call, "IF 的条件必须是布尔值");
                if (branches[1].Type != branches[2].Type)
                {
                    throw FormulaCompileException.At(FormulaErrors.TypeMismatch, call, $"IF 两个分支的类型不同（{branches[1].Type} 与 {branches[2].Type}）");
                }

                var isTrue = Expression.Equal(branches[0].Expression, Expression.Constant(true, typeof(bool?)));
                return new Bound(Expression.Condition(isTrue, branches[1].Expression, branches[2].Expression), branches[1].Type);

            case "AND" or "OR":
                var flags = Args(1);
                ExpectAll(flags, FormulaType.Boolean, call);
                return new Bound(
                    Invoke(call.Name == "AND" ? nameof(FormulaRuntime.And) : nameof(FormulaRuntime.Or), Expression.NewArrayInit(typeof(bool?), flags.Select(item => item.Expression))),
                    FormulaType.Boolean);

            case "NOT":
                var flag = Args(1, 1);
                ExpectAll(flag, FormulaType.Boolean, call);
                return new Bound(Invoke(nameof(FormulaRuntime.Not), flag[0].Expression), FormulaType.Boolean);

            case "ISNULL":
                var subject = Args(1, 1)[0];
                var empty = subject.Type == FormulaType.Text
                    ? (Expression)Expression.Call(typeof(string).GetMethod(nameof(string.IsNullOrEmpty), [typeof(string)])!, subject.Expression)
                    : Expression.Not(Expression.Property(subject.Expression, nameof(Nullable<int>.HasValue)));
                return new Bound(Expression.Convert(empty, typeof(bool?)), FormulaType.Boolean);

            case "COALESCE":
                var candidates = Args(2);
                if (candidates.Any(item => item.Type != candidates[0].Type))
                {
                    throw FormulaCompileException.At(FormulaErrors.TypeMismatch, call, "COALESCE 的参数类型必须一致");
                }

                var folded = candidates[^1].Expression;
                for (var index = candidates.Length - 2; index >= 0; index--)
                {
                    folded = Expression.Coalesce(candidates[index].Expression, folded);
                }

                return new Bound(folded, candidates[0].Type);

            case "CONCAT":
                var parts = Args(1);
                return new Bound(
                    Invoke(nameof(FormulaRuntime.Concat), Expression.NewArrayInit(typeof(string), parts.Select((item, index) => ToText(item, arguments[index])))),
                    FormulaType.Text);

            case "LEN":
                return TextFunction(call, nameof(FormulaRuntime.Length), FormulaType.Number, Args(1, 1));
            case "UPPER":
                return TextFunction(call, nameof(FormulaRuntime.Upper), FormulaType.Text, Args(1, 1));
            case "LOWER":
                return TextFunction(call, nameof(FormulaRuntime.Lower), FormulaType.Text, Args(1, 1));
            case "TRIM":
                return TextFunction(call, nameof(FormulaRuntime.Trim), FormulaType.Text, Args(1, 1));
            case "LEFT" or "RIGHT":
                var slice = Args(2, 2);
                Expect(slice[0], FormulaType.Text, call, $"{call.Name} 的第 1 个参数必须是文本");
                Expect(slice[1], FormulaType.Number, call, $"{call.Name} 的第 2 个参数必须是数字");
                return new Bound(
                    Invoke(call.Name == "LEFT" ? nameof(FormulaRuntime.Left) : nameof(FormulaRuntime.Right), slice[0].Expression, slice[1].Expression),
                    FormulaType.Text);

            case "TODAY":
                Args(0, 0);
                return new Bound(Invoke(nameof(FormulaRuntime.Today), Context), FormulaType.Date);
            case "NOW":
                Args(0, 0);
                return new Bound(Invoke(nameof(FormulaRuntime.Now), Context), FormulaType.DateTime);
            case "DATE":
                return Numbers(nameof(FormulaRuntime.MakeDate), 3) with { Type = FormulaType.Date };

            case "DATEADD":
                var added = Args(3, 3);
                var addType = ExpectDate(added[0], call);
                Expect(added[1], FormulaType.Number, call, "DATEADD 的第 2 个参数必须是数字");
                return new Bound(
                    Invoke(addType == FormulaType.Date ? nameof(FormulaRuntime.AddDate) : nameof(FormulaRuntime.AddDateTime), added[0].Expression, added[1].Expression, Expression.Constant(Unit(call, 2, addType))),
                    addType);

            case "DATEDIFF":
                var diff = Args(3, 3);
                var diffType = ExpectDate(diff[0], call);
                Expect(diff[1], diffType, call, "DATEDIFF 的两个日期类型必须一致");
                return new Bound(
                    Invoke(diffType == FormulaType.Date ? nameof(FormulaRuntime.DiffDate) : nameof(FormulaRuntime.DiffDateTime), diff[0].Expression, diff[1].Expression, Expression.Constant(Unit(call, 2, diffType))),
                    FormulaType.Number);

            case "YEAR" or "MONTH" or "DAY":
                var date = Args(1, 1)[0];
                ExpectDate(date, call);
                var part = call.Name switch
                {
                    "YEAR" => nameof(FormulaRuntime.YearOf),
                    "MONTH" => nameof(FormulaRuntime.MonthOf),
                    _ => nameof(FormulaRuntime.DayOf),
                };
                return new Bound(Invoke(part, date.Expression), FormulaType.Number);

            default:
                throw FormulaCompileException.At(FormulaErrors.UnknownFunction, call, $"函数 {call.Name} 不存在", ("function", call.Name));
        }
    }

    private Bound BindRound(CallNode call, RoundingRule rule, Bound[] args)
    {
        ExpectAll(args, FormulaType.Number, call);
        var literal = call.Arguments[1] switch
        {
            NumberNode number => number.Value,
            UnaryNode { Operator: "-", Operand: NumberNode number } => -number.Value,
            _ => (decimal?)null,
        };
        if (literal is { } scale && (scale != Math.Truncate(scale) || scale is < 0 or > QuantityRounding.MaxScale))
        {
            throw ArgumentError(call, "舍入位数必须是 0–6 的整数");
        }

        return new Bound(Invoke(nameof(FormulaRuntime.Round), args[0].Expression, args[1].Expression, Expression.Constant(rule)), FormulaType.Number);
    }

    private static Bound TextFunction(CallNode call, string method, FormulaType result, Bound[] args)
    {
        Expect(args[0], FormulaType.Text, call, $"{call.Name} 的参数必须是文本");
        return new Bound(Invoke(method, args[0].Expression), result);
    }

    private static DateUnit Unit(CallNode call, int index, FormulaType type)
    {
        if (call.Arguments[index] is not TextNode text || !_units.TryGetValue(text.Value, out var unit))
        {
            throw ArgumentError(call, "单位必须是 \"year\"、\"month\"、\"day\"（日期时间还可用 \"hour\"、\"minute\"）之一的文本");
        }

        return type == FormulaType.Date && unit is DateUnit.Hour or DateUnit.Minute
            ? throw ArgumentError(call, "日期只能按 year、month、day 计算")
            : unit;
    }

    private static FormulaType ExpectDate(Bound value, Node node) =>
        value.Type is FormulaType.Date or FormulaType.DateTime
            ? value.Type
            : throw FormulaCompileException.At(FormulaErrors.TypeMismatch, node, "参数必须是日期或日期时间");

    private static Expression ToText(Bound value, Node node) => value.Type switch
    {
        FormulaType.Text => value.Expression,
        FormulaType.Number or FormulaType.Date or FormulaType.DateTime =>
            Expression.Call(typeof(FormulaRuntime).GetMethod(nameof(FormulaRuntime.ToText), [value.Expression.Type])!, value.Expression),
        _ => throw FormulaCompileException.At(FormulaErrors.TypeMismatch, node, "布尔值不能直接转成文本，请用 IF 转换"),
    };

    private static Bound Expect(Bound value, FormulaType expected, Node node, string detail) =>
        value.Type == expected ? value : throw FormulaCompileException.At(FormulaErrors.TypeMismatch, node, $"{detail}（实际为 {value.Type}）");

    private static void ExpectAll(Bound[] values, FormulaType expected, CallNode call)
    {
        foreach (var value in values)
        {
            Expect(value, expected, call, $"{call.Name} 的参数必须是 {expected}");
        }
    }

    private static FormulaCompileException ArgumentError(CallNode call, string detail) =>
        FormulaCompileException.At(FormulaErrors.ArgumentInvalid, call, $"函数 {call.Name}：{detail}", ("function", call.Name));

    private static MethodCallExpression Invoke(string method, params Expression[] arguments)
    {
        var info = typeof(FormulaRuntime).GetMethod(method, BindingFlags.Public | BindingFlags.Static, [.. arguments.Select(item => item.Type)])
            ?? throw new InvalidOperationException($"FormulaRuntime.{method} 没有匹配 ({string.Join(", ", arguments.Select(item => item.Type.Name))}) 的重载");
        return Expression.Call(info, arguments);
    }
}
