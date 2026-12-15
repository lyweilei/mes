using System.Globalization;
using System.Text;
using BuildingBlocks.Errors;
using Platform.Kernel.Formulas;

namespace Platform.Kernel.Formula;

/// <summary>编译期（解析、类型检查）失败；引擎边界转成 <see cref="AppError"/>。</summary>
internal sealed class FormulaCompileException : Exception
{
    public FormulaCompileException(AppError error)
        : base(error.Detail ?? error.Code.Code) => Error = error;

    public AppError Error { get; }

    public static FormulaCompileException Syntax(int line, int column, string detail) => new(new AppError(
        FormulaErrors.SyntaxError,
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["line"] = line, ["column"] = column },
        detail: detail));

    public static FormulaCompileException At(ErrorCode code, Node node, string detail, params (string Key, object? Value)[] args) => new(new AppError(
        code,
        args.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal),
        detail: $"第 {node.Line} 行第 {node.Column} 列：{detail}"));
}

internal enum TokenKind
{
    Number,
    Text,
    Field,
    Name,
    Operator,
    LeftParen,
    RightParen,
    Comma,
    End,
}

internal readonly record struct Token(TokenKind Kind, string Text, int Line, int Column);

/// <summary>词法分析：数字、双引号文本（<c>""</c> 表示引号）、<c>[字段键]</c>、名称、运算符。</summary>
internal static class Lexer
{
    public static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var line = 1;
        var column = 1;
        var index = 0;

        void Advance()
        {
            if (source[index] == '\n')
            {
                line++;
                column = 1;
            }
            else
            {
                column++;
            }

            index++;
        }

        while (index < source.Length)
        {
            var c = source[index];
            var startLine = line;
            var startColumn = column;

            if (char.IsWhiteSpace(c))
            {
                Advance();
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && index + 1 < source.Length && char.IsAsciiDigit(source[index + 1])))
            {
                var start = index;
                while (index < source.Length && char.IsAsciiDigit(source[index]))
                {
                    Advance();
                }

                if (index < source.Length && source[index] == '.')
                {
                    Advance();
                    while (index < source.Length && char.IsAsciiDigit(source[index]))
                    {
                        Advance();
                    }
                }

                tokens.Add(new Token(TokenKind.Number, source[start..index], startLine, startColumn));
            }
            else if (c == '"')
            {
                Advance();
                var text = new StringBuilder();
                var closed = false;
                while (index < source.Length)
                {
                    if (source[index] == '"')
                    {
                        if (index + 1 < source.Length && source[index + 1] == '"')
                        {
                            text.Append('"');
                            Advance();
                            Advance();
                            continue;
                        }

                        Advance();
                        closed = true;
                        break;
                    }

                    text.Append(source[index]);
                    Advance();
                }

                if (!closed)
                {
                    throw FormulaCompileException.Syntax(startLine, startColumn, "文本没有结束引号");
                }

                tokens.Add(new Token(TokenKind.Text, text.ToString(), startLine, startColumn));
            }
            else if (c == '[')
            {
                Advance();
                var start = index;
                while (index < source.Length && source[index] != ']' && source[index] != '[' && source[index] != '\n')
                {
                    Advance();
                }

                if (index >= source.Length || source[index] != ']')
                {
                    throw FormulaCompileException.Syntax(startLine, startColumn, "字段引用缺少右方括号");
                }

                var key = source[start..index].Trim();
                Advance();
                if (!IsFieldKey(key))
                {
                    throw FormulaCompileException.Syntax(startLine, startColumn, "字段键只能包含字母、数字、下划线和点");
                }

                tokens.Add(new Token(TokenKind.Field, key, startLine, startColumn));
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = index;
                while (index < source.Length && (char.IsAsciiLetterOrDigit(source[index]) || source[index] == '_'))
                {
                    Advance();
                }

                tokens.Add(new Token(TokenKind.Name, source[start..index], startLine, startColumn));
            }
            else if (c == '(')
            {
                Advance();
                tokens.Add(new Token(TokenKind.LeftParen, "(", startLine, startColumn));
            }
            else if (c == ')')
            {
                Advance();
                tokens.Add(new Token(TokenKind.RightParen, ")", startLine, startColumn));
            }
            else if (c == ',')
            {
                Advance();
                tokens.Add(new Token(TokenKind.Comma, ",", startLine, startColumn));
            }
            else if (c is '+' or '-' or '*' or '/' or '%' or '&' or '=')
            {
                Advance();
                tokens.Add(new Token(TokenKind.Operator, c.ToString(), startLine, startColumn));
            }
            else if (c is '<' or '>' or '!')
            {
                Advance();
                var op = c.ToString();
                if (index < source.Length && (source[index] == '=' || (c == '<' && source[index] == '>')))
                {
                    op += source[index];
                    Advance();
                }

                if (op == "!")
                {
                    throw FormulaCompileException.Syntax(startLine, startColumn, "不认识的符号“!”（不等于写作 <> 或 !=）");
                }

                tokens.Add(new Token(TokenKind.Operator, op, startLine, startColumn));
            }
            else
            {
                throw FormulaCompileException.Syntax(startLine, startColumn, $"不认识的符号“{c}”");
            }
        }

        tokens.Add(new Token(TokenKind.End, string.Empty, line, column));
        return tokens;
    }

    private static bool IsFieldKey(string key) =>
        key.Length > 0
        && (char.IsAsciiLetter(key[0]) || key[0] == '_')
        && key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.');
}

internal abstract record Node(int Line, int Column);

internal sealed record NumberNode(decimal Value, int Line, int Column) : Node(Line, Column);

internal sealed record TextNode(string Value, int Line, int Column) : Node(Line, Column);

internal sealed record BooleanNode(bool Value, int Line, int Column) : Node(Line, Column);

internal sealed record FieldNode(string Key, int Line, int Column) : Node(Line, Column);

internal sealed record UnaryNode(string Operator, Node Operand, int Line, int Column) : Node(Line, Column);

internal sealed record BinaryNode(string Operator, Node Left, Node Right, int Line, int Column) : Node(Line, Column);

internal sealed record CallNode(string Name, IReadOnlyList<Node> Arguments, int Line, int Column) : Node(Line, Column);

internal sealed record ParsedFormula(Node Root, IReadOnlyList<string> References);

/// <summary>
/// 递归下降解析。优先级由低到高：比较（= &lt;&gt; != &lt; &lt;= &gt; &gt;=，不可连写）→ 文本连接 <c>&amp;</c> → 加减 → 乘除取余 → 一元正负 → 括号 / 函数调用 / 字面量 / 字段引用。
/// </summary>
internal sealed class Parser
{
    /// <summary>公式最大长度（字符）。</summary>
    public const int MaxLength = 2000;

    /// <summary>括号 / 运算嵌套的最大深度。</summary>
    public const int MaxDepth = 32;

    private readonly List<Token> _tokens;
    private readonly List<string> _references = [];
    private int _position;
    private int _depth;

    private Parser(List<Token> tokens) => _tokens = tokens;

    public static ParsedFormula Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaxLength)
        {
            throw new FormulaCompileException(new AppError(
                FormulaErrors.TooComplex,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxLength },
                detail: "公式过长"));
        }

        var parser = new Parser(Lexer.Tokenize(source));
        var root = parser.ParseComparison();
        if (parser.Current.Kind != TokenKind.End)
        {
            throw parser.Unexpected();
        }

        return new ParsedFormula(root, parser._references);
    }

    private Token Current => _tokens[_position];

    private Token Take() => _tokens[_position++];

    private FormulaCompileException Unexpected() => FormulaCompileException.Syntax(
        Current.Line,
        Current.Column,
        Current.Kind == TokenKind.End ? "公式不完整" : $"此处不应出现“{Current.Text}”");

    private bool IsOperator(params string[] operators) =>
        Current.Kind == TokenKind.Operator && operators.Contains(Current.Text, StringComparer.Ordinal);

    private Node ParseComparison()
    {
        var left = ParseConcat();
        if (IsOperator("=", "<>", "!=", "<", "<=", ">", ">="))
        {
            var op = Take();
            var right = ParseConcat();
            left = new BinaryNode(op.Text == "!=" ? "<>" : op.Text, left, right, op.Line, op.Column);
            if (IsOperator("=", "<>", "!=", "<", "<=", ">", ">="))
            {
                throw FormulaCompileException.Syntax(Current.Line, Current.Column, "比较不能连写，请用 AND 连接");
            }
        }

        return left;
    }

    private Node ParseConcat() => ParseLeftAssociative(ParseAdditive, "&");

    private Node ParseAdditive() => ParseLeftAssociative(ParseMultiplicative, "+", "-");

    private Node ParseMultiplicative() => ParseLeftAssociative(ParseUnary, "*", "/", "%");

    private Node ParseLeftAssociative(Func<Node> operand, params string[] operators)
    {
        var left = operand();
        while (IsOperator(operators))
        {
            var op = Take();
            var right = operand();
            left = new BinaryNode(op.Text, left, right, op.Line, op.Column);
        }

        return left;
    }

    private Node ParseUnary()
    {
        if (IsOperator("-", "+"))
        {
            Enter();
            var op = Take();
            var operand = ParseUnary();
            _depth--;
            return new UnaryNode(op.Text, operand, op.Line, op.Column);
        }

        return ParsePrimary();
    }

    private Node ParsePrimary()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Number:
                Take();
                return decimal.TryParse(token.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    ? new NumberNode(number, token.Line, token.Column)
                    : throw FormulaCompileException.Syntax(token.Line, token.Column, "数字超出范围");

            case TokenKind.Text:
                Take();
                return new TextNode(token.Text, token.Line, token.Column);

            case TokenKind.Field:
                Take();
                if (!_references.Contains(token.Text, StringComparer.Ordinal))
                {
                    _references.Add(token.Text);
                }

                return new FieldNode(token.Text, token.Line, token.Column);

            case TokenKind.LeftParen:
                Take();
                Enter();
                var inner = ParseComparison();
                _depth--;
                if (Current.Kind != TokenKind.RightParen)
                {
                    throw Current.Kind == TokenKind.End
                        ? FormulaCompileException.Syntax(token.Line, token.Column, "括号没有闭合")
                        : Unexpected();
                }

                Take();
                return inner;

            case TokenKind.Name:
                Take();
                if (Current.Kind == TokenKind.LeftParen)
                {
                    return ParseCall(token);
                }

                if (token.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
                {
                    return new BooleanNode(true, token.Line, token.Column);
                }

                if (token.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                {
                    return new BooleanNode(false, token.Line, token.Column);
                }

                throw FormulaCompileException.Syntax(token.Line, token.Column, $"“{token.Text}”不是函数；引用字段请写成 [字段键]");

            default:
                throw Unexpected();
        }
    }

    private CallNode ParseCall(Token name)
    {
        Take(); // (
        Enter();
        var arguments = new List<Node>();
        if (Current.Kind != TokenKind.RightParen)
        {
            while (true)
            {
                arguments.Add(ParseComparison());
                if (Current.Kind == TokenKind.Comma)
                {
                    Take();
                    continue;
                }

                break;
            }
        }

        _depth--;
        if (Current.Kind != TokenKind.RightParen)
        {
            throw Current.Kind == TokenKind.End
                ? FormulaCompileException.Syntax(name.Line, name.Column, $"函数 {name.Text} 的括号没有闭合")
                : Unexpected();
        }

        Take();
        return new CallNode(name.Text.ToUpperInvariant(), arguments, name.Line, name.Column);
    }

    private void Enter()
    {
        if (++_depth > MaxDepth)
        {
            throw new FormulaCompileException(new AppError(
                FormulaErrors.TooComplex,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxLength },
                detail: "公式嵌套过深"));
        }
    }
}
