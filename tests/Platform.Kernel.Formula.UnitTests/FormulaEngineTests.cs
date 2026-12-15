using BuildingBlocks.Errors;
using Platform.Kernel.Formulas;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Formula.UnitTests;

public sealed class FormulaEngineTests
{
    private static readonly FormulaSchema _schema = new(new Dictionary<string, FormulaType>
    {
        ["setup_hours"] = FormulaType.Number,
        ["unit_hours"] = FormulaType.Number,
        ["batch_size"] = FormulaType.Number,
        ["name"] = FormulaType.Text,
        ["enabled"] = FormulaType.Boolean,
        ["start_on"] = FormulaType.Date,
        ["end_on"] = FormulaType.Date,
        ["start_at"] = FormulaType.DateTime,
        ["end_at"] = FormulaType.DateTime,
        ["ext.color"] = FormulaType.Text,
    });

    private static readonly DateTimeOffset _now = new(2026, 12, 15, 10, 30, 0, TimeSpan.Zero);

    private readonly FormulaEngine _engine = new(new FixedTimeProvider(_now));

    private static Dictionary<string, object?> Values(params (string Key, object? Value)[] items) =>
        items.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);

    private object? Run(string expression, FieldType resultType, params (string Key, object? Value)[] values)
    {
        var result = _engine.Evaluate(expression, _schema, resultType, Values(values));
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? $"{expression} → {result.Error.Code.Code} {result.Error.Detail}" : null);
        return result.Value.Value;
    }

    private AppError Fails(string expression, FieldType resultType, params (string Key, object? Value)[] values)
    {
        var result = _engine.Evaluate(expression, _schema, resultType, Values(values));
        result.IsFailure.ShouldBeTrue($"{expression} 应当失败");
        return result.Error;
    }

    [Fact]
    public void StandardHours_FollowsPrdExample()
    {
        // PRD F-K06：标准工时 = 准备工时 + 单件工时 × 标准批量
        var value = Run("[setup_hours] + [unit_hours] * [batch_size]", FieldType.Decimal, ("setup_hours", 0.5m), ("unit_hours", "0.25"), ("batch_size", 100));

        value.ShouldBe(25.5m);
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("10 - 4 - 3", 3)]
    [InlineData("-2 * -3", 6)]
    [InlineData("--5", 5)]
    [InlineData("7 % 4", 3)]
    [InlineData("10 / 4", 2.5)]
    [InlineData("0.1 + 0.2", 0.3)]
    [InlineData(".5 + 1", 1.5)]
    public void Arithmetic_UsesDecimalAndStandardPrecedence(string expression, double expected) =>
        Run(expression, FieldType.Decimal).ShouldBe((decimal)expected);

    [Fact]
    public void Arithmetic_WithNullOperand_IsNull()
    {
        Run("[setup_hours] + 1", FieldType.Decimal).ShouldBeNull();
        Run("[setup_hours] + 1", FieldType.Decimal, ("setup_hours", null)).ShouldBeNull();
    }

    [Fact]
    public void Division_ByZero_FailsWithDedicatedCode()
    {
        Fails("1 / ([batch_size] - [batch_size])", FieldType.Decimal, ("batch_size", 3)).Code.ShouldBe(FormulaErrors.DivisionByZero);
        Fails("1 % 0", FieldType.Decimal).Code.ShouldBe(FormulaErrors.DivisionByZero);
    }

    [Fact]
    public void Overflow_FailsInsteadOfThrowing() =>
        Fails("79228162514264337593543950335 * 2", FieldType.Decimal).Code.ShouldBe(FormulaErrors.EvaluationFailed);

    [Theory]
    [InlineData("ROUND(2.5, 0)", 3)]
    [InlineData("ROUND(-2.5, 0)", -3)]
    [InlineData("ROUND(1.2345, 2)", 1.23)]
    [InlineData("ROUNDUP(1.2301, 2)", 1.24)]
    [InlineData("ROUNDUP(-1.2301, 2)", -1.24)]
    [InlineData("ROUNDDOWN(-1.239, 2)", -1.23)]
    [InlineData("FLOOR(-1.5)", -2)]
    [InlineData("CEILING(1.2)", 2)]
    [InlineData("ABS(-3.5)", 3.5)]
    [InlineData("MIN(3, 1, 2)", 1)]
    [InlineData("MAX(3, 1, 2)", 3)]
    public void NumberFunctions_ReturnExpected(string expression, double expected) =>
        Run(expression, FieldType.Decimal).ShouldBe((decimal)expected);

    [Fact]
    public void MinMax_IgnoreNulls()
    {
        Run("MAX([setup_hours], [unit_hours])", FieldType.Decimal, ("unit_hours", 2)).ShouldBe(2m);
        Run("MIN([setup_hours], [unit_hours])", FieldType.Decimal).ShouldBeNull();
    }

    [Fact]
    public void Rounding_AgreesWithKernelQuantityRounding()
    {
        foreach (var (value, scale) in new[] { (1.005m, 2), (2.5m, 0), (-0.0000005m, 6), (123.4567891m, 6) })
        {
            var expected = Platform.Kernel.Quantities.QuantityRounding.Round(value, scale, Platform.Kernel.Quantities.RoundingRule.Up);
            Run($"ROUNDUP({value.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {scale})", FieldType.Decimal).ShouldBe(expected);
        }
    }

    [Theory]
    [InlineData("ROUND(1, 7)")]
    [InlineData("ROUND(1, -1)")]
    [InlineData("ROUND(1, 1.5)")]
    public void Round_LiteralScaleOutOfRange_RejectedAtCheck(string expression) =>
        _engine.Check(expression, _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.ArgumentInvalid);

    [Fact]
    public void Round_DynamicScaleOutOfRange_FailsAtEvaluation() =>
        Fails("ROUND(1, [batch_size])", FieldType.Decimal, ("batch_size", 9)).Code.ShouldBe(FormulaErrors.EvaluationFailed);

    [Fact]
    public void IntegerResult_IsRoundedHalfUp()
    {
        Run("2.5", FieldType.Integer).ShouldBe(3L);
        Run("[batch_size] / 3", FieldType.Integer, ("batch_size", 10)).ShouldBe(3L);
        Run("[batch_size]", FieldType.Integer).ShouldBeNull();
    }

    [Fact]
    public void If_PicksBranch_NullConditionTakesElse()
    {
        Run("IF([batch_size] > 10, \"大批量\", \"小批量\")", FieldType.Text, ("batch_size", 11)).ShouldBe("大批量");
        Run("IF([batch_size] > 10, \"大批量\", \"小批量\")", FieldType.Text, ("batch_size", 10)).ShouldBe("小批量");
        Run("IF([batch_size] > 10, \"大批量\", \"小批量\")", FieldType.Text).ShouldBe("小批量");
    }

    [Fact]
    public void If_IsLazy_DoesNotEvaluateUntakenBranch() =>
        Run("IF([batch_size] = 0, 0, 100 / [batch_size])", FieldType.Decimal, ("batch_size", 0)).ShouldBe(0m);

    [Fact]
    public void Logic_UsesThreeValuedSemantics()
    {
        Run("AND([enabled], [batch_size] > 1)", FieldType.Switch, ("enabled", true), ("batch_size", 2)).ShouldBe(true);
        Run("AND([enabled], [batch_size] > 1)", FieldType.Switch, ("enabled", false)).ShouldBe(false); // false 压过 null
        Run("AND([enabled], [batch_size] > 1)", FieldType.Switch, ("enabled", true)).ShouldBeNull();
        Run("OR([enabled], [batch_size] > 1)", FieldType.Switch, ("batch_size", 5)).ShouldBe(true); // true 压过 null
        Run("OR([enabled], [batch_size] > 1)", FieldType.Switch).ShouldBeNull();
        Run("NOT([enabled])", FieldType.Switch, ("enabled", false)).ShouldBe(true);
        Run("NOT([enabled])", FieldType.Switch).ShouldBeNull();
    }

    [Fact]
    public void Comparison_CoversAllTypes()
    {
        Run("[batch_size] >= 5", FieldType.Switch, ("batch_size", 5)).ShouldBe(true);
        Run("[batch_size] <> 5", FieldType.Switch, ("batch_size", 5)).ShouldBe(false);
        Run("[batch_size] != 6", FieldType.Switch, ("batch_size", 5)).ShouldBe(true);
        Run("[name] = \"A\"", FieldType.Switch, ("name", "A")).ShouldBe(true);
        Run("[name] = \"a\"", FieldType.Switch, ("name", "A")).ShouldBe(false); // 区分大小写
        Run("[name] < \"B\"", FieldType.Switch, ("name", "A")).ShouldBe(true);
        Run("[enabled] = TRUE", FieldType.Switch, ("enabled", true)).ShouldBe(true);
        Run("[start_on] < [end_on]", FieldType.Switch, ("start_on", new DateOnly(2026, 1, 1)), ("end_on", new DateOnly(2026, 1, 2))).ShouldBe(true);
        Run("[start_at] < [end_at]", FieldType.Switch, ("start_at", _now), ("end_at", _now.AddHours(1))).ShouldBe(true);
        Run("[name] = \"A\"", FieldType.Switch).ShouldBeNull();
    }

    [Fact]
    public void IsNull_CoalesceAndText()
    {
        Run("ISNULL([name])", FieldType.Switch).ShouldBe(true);
        Run("ISNULL([name])", FieldType.Switch, ("name", string.Empty)).ShouldBe(true);
        Run("ISNULL([batch_size])", FieldType.Switch, ("batch_size", 0)).ShouldBe(false);
        Run("COALESCE([setup_hours], [unit_hours], 9)", FieldType.Decimal).ShouldBe(9m);
        Run("COALESCE([setup_hours], [unit_hours], 9)", FieldType.Decimal, ("unit_hours", 2)).ShouldBe(2m);
        Run("COALESCE([name], \"无\")", FieldType.Text).ShouldBe("无");
    }

    [Fact]
    public void TextFunctions_WorkByCodePoints()
    {
        Run("CONCAT([name], \"-\", [batch_size])", FieldType.Text, ("name", "螺丝"), ("batch_size", 100.50m)).ShouldBe("螺丝-100.5");
        Run("[name] & \"/\" & [ext.color]", FieldType.Text, ("name", "A"), ("ext.color", "红")).ShouldBe("A/红");
        Run("CONCAT([name], \"x\")", FieldType.Text).ShouldBe("x"); // 空值当空串
        Run("LEN([name])", FieldType.Integer, ("name", "a😀b")).ShouldBe(3L);
        Run("LEFT([name], 2)", FieldType.Text, ("name", "a😀b")).ShouldBe("a😀");
        Run("RIGHT([name], 2)", FieldType.Text, ("name", "a😀b")).ShouldBe("😀b");
        Run("UPPER(TRIM([name]))", FieldType.Text, ("name", "  abc ")).ShouldBe("ABC");
        Run("LOWER(\"AbC\")", FieldType.Text).ShouldBe("abc");
        Run("\"他说\"\"好\"\"\"", FieldType.Text).ShouldBe("他说\"好\"");
        Fails("LEFT([name], -1)", FieldType.Text, ("name", "abc")).Code.ShouldBe(FormulaErrors.EvaluationFailed);
    }

    [Fact]
    public void DateFunctions_UseTimeProvider()
    {
        Run("TODAY()", FieldType.Date).ShouldBe(new DateOnly(2026, 12, 15));
        Run("NOW()", FieldType.DateTime).ShouldBe(_now);
        Run("DATE(2024, 2, 29)", FieldType.Date).ShouldBe(new DateOnly(2024, 2, 29));
        Fails("DATE(2025, 2, 29)", FieldType.Date).Code.ShouldBe(FormulaErrors.EvaluationFailed);
        Run("DATEADD([start_on], 30, \"day\")", FieldType.Date, ("start_on", "2026-12-15")).ShouldBe(new DateOnly(2027, 1, 14));
        Run("DATEADD([start_on], 1, \"month\")", FieldType.Date, ("start_on", new DateOnly(2026, 1, 31))).ShouldBe(new DateOnly(2026, 2, 28));
        Run("DATEADD([start_on], -1, \"year\")", FieldType.Date, ("start_on", new DateOnly(2026, 6, 1))).ShouldBe(new DateOnly(2025, 6, 1));
        Run("DATEADD([start_at], 90, \"minute\")", FieldType.DateTime, ("start_at", _now)).ShouldBe(_now.AddMinutes(90));
        Run("YEAR([start_on]) * 100 + MONTH([start_on])", FieldType.Integer, ("start_on", new DateOnly(2026, 12, 1))).ShouldBe(202612L);
        Run("DAY([start_at])", FieldType.Integer, ("start_at", _now)).ShouldBe(15L);
    }

    [Theory]
    [InlineData("2026-01-31", "2026-02-28", "day", 28)]
    [InlineData("2026-01-31", "2026-02-28", "month", 0)]
    [InlineData("2026-01-15", "2026-03-15", "month", 2)]
    [InlineData("2026-03-15", "2026-01-16", "month", -1)]
    [InlineData("2024-03-01", "2026-02-28", "year", 1)]
    [InlineData("2026-03-02", "2026-03-01", "day", -1)]
    public void DateDiff_CountsWholeUnits(string start, string end, string unit, int expected) =>
        Run($"DATEDIFF([start_on], [end_on], \"{unit}\")", FieldType.Integer, ("start_on", start), ("end_on", end)).ShouldBe((long)expected);

    [Fact]
    public void DateTimeDiff_TruncatesToWholeUnits() =>
        Run("DATEDIFF([start_at], [end_at], \"hour\")", FieldType.Decimal, ("start_at", _now), ("end_at", _now.AddMinutes(150))).ShouldBe(2m);

    [Fact]
    public void DateTimeDiff_Months_ConsidersTimeOfDay()
    {
        var start = new DateTimeOffset(2026, 1, 15, 23, 0, 0, TimeSpan.Zero);
        Run("DATEDIFF([start_at], [end_at], \"month\")", FieldType.Integer, ("start_at", start), ("end_at", start.AddMonths(1).AddHours(-23))).ShouldBe(0L);
        Run("DATEDIFF([start_at], [end_at], \"month\")", FieldType.Integer, ("start_at", start), ("end_at", start.AddMonths(1))).ShouldBe(1L);
    }

    [Fact]
    public void FunctionNames_AreCaseInsensitive_FieldKeysAreNot()
    {
        Run("round(1.5, 0)", FieldType.Decimal).ShouldBe(2m);
        _engine.Check("[Batch_Size]", _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.UnknownField);
    }

    [Fact]
    public void Check_ReturnsTypeAndDistinctReferencesInOrder()
    {
        var result = _engine.Check("[unit_hours] * [batch_size] + [setup_hours] + [unit_hours]", _schema, FieldType.Decimal);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Type.ShouldBe(FormulaType.Number);
        result.Value.References.ShouldBe(["unit_hours", "batch_size", "setup_hours"]);
    }

    [Theory]
    [InlineData("[name] + 1", "type_mismatch")]
    [InlineData("1 = \"1\"", "type_mismatch")]
    [InlineData("[enabled] > TRUE", "type_mismatch")]
    [InlineData("IF(1, 2, 3)", "type_mismatch")]
    [InlineData("IF(TRUE, 1, \"a\")", "type_mismatch")]
    [InlineData("-\"a\"", "type_mismatch")]
    [InlineData("CONCAT(TRUE)", "type_mismatch")]
    [InlineData("DATEADD(1, 1, \"day\")", "type_mismatch")]
    [InlineData("DATEDIFF([start_on], [start_at], \"day\")", "type_mismatch")]
    [InlineData("[missing] + 1", "unknown_field")]
    [InlineData("FOO(1)", "unknown_function")]
    [InlineData("ROUND(1)", "argument_invalid")]
    [InlineData("TODAY(1)", "argument_invalid")]
    [InlineData("DATEADD([start_on], 1, \"hour\")", "argument_invalid")]
    [InlineData("DATEADD([start_on], 1, [name])", "argument_invalid")]
    [InlineData("MIN()", "argument_invalid")]
    public void Check_InvalidFormula_ReportsSpecificCode(string expression, string code) =>
        _engine.Check(expression, _schema, FieldType.Decimal).Error.Code.Code.ShouldBe($"kernel.formula.{code}");

    [Theory]
    [InlineData("", 1, 1)]
    [InlineData("1 +", 1, 4)]
    [InlineData("1 + * 2", 1, 5)]
    [InlineData("(1 + 2", 1, 1)]
    [InlineData("ROUND(1, 2", 1, 1)]
    [InlineData("1 2", 1, 3)]
    [InlineData("1 < 2 < 3", 1, 7)]
    [InlineData("\"abc", 1, 1)]
    [InlineData("[a b]", 1, 1)]
    [InlineData("[abc", 1, 1)]
    [InlineData("[]", 1, 1)]
    [InlineData("1 + #", 1, 5)]
    [InlineData("! 1", 1, 1)]
    [InlineData("setup_hours + 1", 1, 1)]
    [InlineData("1 +\n  )", 2, 3)]
    public void Check_SyntaxError_ReportsLineAndColumn(string expression, int line, int column)
    {
        var error = _engine.Check(expression, _schema, FieldType.Decimal).Error;

        error.Code.ShouldBe(FormulaErrors.SyntaxError);
        error.Args["line"].ShouldBe(line);
        error.Args["column"].ShouldBe(column);
    }

    [Fact]
    public void Check_ResultTypeMustMatchFieldType()
    {
        _engine.Check("[name]", _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.TypeMismatch);
        _engine.Check("1 + 1", _schema, FieldType.Text).Error.Code.ShouldBe(FormulaErrors.TypeMismatch);
        _engine.Check("1 + 1", _schema, FieldType.Integer).IsSuccess.ShouldBeTrue();
        _engine.Check("1 > 0", _schema, FieldType.Switch).IsSuccess.ShouldBeTrue();
        _engine.Check("TODAY()", _schema, FieldType.DateTime).Error.Code.ShouldBe(FormulaErrors.TypeMismatch);
        _engine.Check("1", _schema, FieldType.MultiSelect).Error.Code.ShouldBe(FormulaErrors.TypeMismatch);
    }

    [Fact]
    public void Check_TooLongOrTooDeep_IsRejected()
    {
        _engine.Check(new string('1', 2001), _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.TooComplex);
        _engine.Check(new string('(', 40) + "1" + new string(')', 40), _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.TooComplex);
        _engine.Check(new string('-', 40) + "1", _schema, FieldType.Decimal).Error.Code.ShouldBe(FormulaErrors.TooComplex);
        _engine.Check(new string('(', 20) + "1" + new string(')', 20), _schema, FieldType.Decimal).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Evaluate_WrongValueType_FailsWithoutThrowing()
    {
        Fails("[batch_size] + 1", FieldType.Decimal, ("batch_size", "abc")).Code.ShouldBe(FormulaErrors.EvaluationFailed);
        Fails("[name]", FieldType.Text, ("name", 5)).Code.ShouldBe(FormulaErrors.EvaluationFailed);
        Fails("[enabled]", FieldType.Switch, ("enabled", "yes")).Code.ShouldBe(FormulaErrors.EvaluationFailed);
    }

    [Fact]
    public void CompiledFormula_IsCachedAcrossCalls()
    {
        var values = Values(("batch_size", 2));
        _engine.Evaluate("[batch_size] * 3", _schema, FieldType.Decimal, values);
        var compiledCount = _engine.CompiledCount;

        for (var index = 0; index < 5; index++)
        {
            _engine.Evaluate("[batch_size] * 3", _schema, FieldType.Decimal, values);
        }

        _engine.CompiledCount.ShouldBe(compiledCount);
        _engine.Check("[batch_size] * 3", _schema, FieldType.Decimal).IsSuccess.ShouldBeTrue();
        _engine.CompiledCount.ShouldBe(compiledCount);
    }

    [Fact]
    public void CompiledFormula_IsKeyedByFieldTypes_NotSharedAcrossDifferentSchemas()
    {
        var textSchema = new FormulaSchema(new Dictionary<string, FormulaType> { ["x"] = FormulaType.Text });
        var numberSchema = new FormulaSchema(new Dictionary<string, FormulaType> { ["x"] = FormulaType.Number });

        _engine.Check("[x]", textSchema, FieldType.Text).IsSuccess.ShouldBeTrue();
        _engine.Check("[x]", numberSchema, FieldType.Text).Error.Code.ShouldBe(FormulaErrors.TypeMismatch);
        _engine.Evaluate("[x]", numberSchema, FieldType.Decimal, Values(("x", 7))).Value.Value.ShouldBe(7m);
    }

    [Fact]
    public async Task Evaluate_IsThreadSafe()
    {
        var tasks = Enumerable.Range(0, 64).Select(index => Task.Run(() =>
            _engine.Evaluate("[batch_size] * 2", _schema, FieldType.Decimal, Values(("batch_size", index))).Value.Value));

        var results = await Task.WhenAll(tasks);

        results.ShouldBe(Enumerable.Range(0, 64).Select(index => (object?)(index * 2m)));
    }

    [Fact]
    public void Functions_AreListedWithUniqueNamesAndSignatures()
    {
        _engine.Functions.Select(item => item.Name).ShouldBeUnique();
        _engine.Functions.ShouldAllBe(item => item.Signature.StartsWith(item.Name + "(", StringComparison.Ordinal));
        _engine.Functions.First(item => item.Name == "ROUND").DescriptionKey.ShouldBe("formula.kernel.function.round");
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
