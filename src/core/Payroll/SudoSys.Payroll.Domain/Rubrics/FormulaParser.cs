using System.Globalization;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>
/// Descida recursiva. Vírgula é o separador decimal e <c>;</c> separa argumentos; ponto é recusado porque
/// <c>1.000</c> é ambíguo.
/// </summary>
internal sealed class FormulaParser
{
    private const int MaxNodes = 200;
    private const int MaxDepth = 32;

    private readonly string _text;
    private int _position;
    private int _nodes;
    private int _depth;

    private FormulaParser(string text) => _text = text;

    public static Result<Formula> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result.Failure<Formula>(new Error("payroll.formula.empty", "The formula is empty."));
        }

        if (text.Length > Formula.MaxLength)
        {
            return Result.Failure<Formula>(new Error("payroll.formula.too_long", "The formula is too long."));
        }

        var parser = new FormulaParser(text.ToUpperInvariant());
        try
        {
            var root = parser.Sum();
            parser.SkipSpaces();
            return parser._position == parser._text.Length
                ? Result.Success(new Formula(root))
                : throw parser.Fail("unexpected", "Unexpected character");
        }
        catch (ParseException exception)
        {
            return Result.Failure<Formula>(exception.Error);
        }
    }

    private Formula.Node Sum()
    {
        var node = Product();
        while (Accept('+', '-') is { } symbol)
        {
            node = Count(new Formula.Binary(symbol, node, Product()));
        }

        return node;
    }

    private Formula.Node Product()
    {
        var node = Unary();
        while (Accept('*', '/') is { } symbol)
        {
            node = Count(new Formula.Binary(symbol, node, Unary()));
        }

        return node;
    }

    // Todo aninhamento passa por aqui: é onde a recursão é limitada.
    private Formula.Node Unary()
    {
        if (++_depth > MaxDepth)
        {
            throw Fail("too_deep", "The formula is nested too deeply");
        }

        var node = Accept('-') is null ? Primary() : Count(new Formula.Negate(Unary()));
        _depth--;
        return node;
    }

    private Formula.Node Primary()
    {
        SkipSpaces();
        if (Accept('(') is not null)
        {
            var inner = Sum();
            Expect(')');
            return inner;
        }

        if (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
        {
            return Count(new Formula.Number(NumberLiteral()));
        }

        var start = _position;
        while (_position < _text.Length && char.IsAsciiLetter(_text[_position]))
        {
            _position++;
        }

        var name = _text[start.._position];
        if (name.Length == 0)
        {
            throw Fail("unexpected", "A number, a name or a parenthesis was expected");
        }

        if (Accept('(') is null)
        {
            return Variables.All.ContainsKey(name)
                ? Count(new Formula.Variable(name))
                : throw FailAt(start, "unknown_name", $"Unknown name {name}");
        }

        return name switch
        {
            "V" or "R" => RubricCall(name == "R"),
            "SE" => Conditional(),
            "MIN" or "MAX" => Call(name, 2, int.MaxValue),
            "ABS" => Call(name, 1, 1),
            "ARRED" or "TRUNCAR" => Rounding(name),
            _ => throw FailAt(start, "unknown_function", $"Unknown function {name}"),
        };
    }

    private Formula.Node RubricCall(bool reference)
    {
        SkipSpaces();
        var start = _position;
        var code = NumberLiteral();
        if (code != decimal.Truncate(code) || code is < 1 or > Rubric.MaxCode)
        {
            throw FailAt(start, "rubric_code", "A rubric code was expected");
        }

        Expect(')');
        return Count(new Formula.Rubric(reference, (int)code));
    }

    private Formula.Node Conditional()
    {
        var left = Sum();
        SkipSpaces();
        var start = _position;
        while (_position < _text.Length && _text[_position] is '<' or '>' or '=')
        {
            _position++;
        }

        var symbol = _text[start.._position];
        if (symbol is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
        {
            throw FailAt(start, "condition_expected", "SE starts with a comparison");
        }

        var condition = Count(new Formula.Comparison(symbol, left, Sum()));
        Expect(';');
        var whenTrue = Sum();
        Expect(';');
        var whenFalse = Sum();
        Expect(')');
        return Count(new Formula.Call("SE", [condition, whenTrue, whenFalse]));
    }

    private Formula.Node Call(string name, int minimum, int maximum)
    {
        var start = _position;
        var arguments = new List<Formula.Node> { Sum() };
        while (Accept(';') is not null)
        {
            arguments.Add(Sum());
        }

        Expect(')');
        return arguments.Count >= minimum && arguments.Count <= maximum
            ? Count(new Formula.Call(name, arguments))
            : throw FailAt(start, "arguments", $"Wrong number of arguments for {name}");
    }

    private Formula.Node Rounding(string name)
    {
        var value = Sum();
        Expect(';');
        SkipSpaces();
        var start = _position;
        var places = NumberLiteral();
        if (places != decimal.Truncate(places) || places > 6)
        {
            throw FailAt(start, "arguments", $"{name} takes 0 to 6 decimal places");
        }

        Expect(')');
        return Count(new Formula.Call(name, [value, new Formula.Number(places)]));
    }

    private decimal NumberLiteral()
    {
        SkipSpaces();
        var start = _position;
        Digits();
        if (_position < _text.Length && _text[_position] == ',')
        {
            _position++;
            var fraction = _position;
            Digits();
            if (fraction == _position)
            {
                throw Fail("number", "Digits were expected after the comma");
            }
        }

        if (_position < _text.Length && _text[_position] == '.')
        {
            throw Fail("decimal_point", "Use a comma for decimals and no thousands separator");
        }

        var literal = _text[start.._position].Replace(',', '.');
        return decimal.TryParse(literal, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw FailAt(start, "number", "A number was expected");
    }

    private void Digits()
    {
        while (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
        {
            _position++;
        }
    }

    private Formula.Node Count(Formula.Node node) =>
        ++_nodes <= MaxNodes ? node : throw Fail("too_complex", "The formula has too many terms");

    private char? Accept(char first, char second = '\0')
    {
        SkipSpaces();
        // Sem segundo símbolo, o padrão não pode casar com um caractere nulo que venha no texto.
        if (_position >= _text.Length
            || (_text[_position] != first && (second == '\0' || _text[_position] != second)))
        {
            return null;
        }

        return _text[_position++];
    }

    private void Expect(char symbol)
    {
        if (Accept(symbol) is null)
        {
            throw Fail("expected", $"'{symbol}' was expected");
        }
    }

    private void SkipSpaces()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
        {
            _position++;
        }
    }

    private ParseException Fail(string code, string detail) => FailAt(_position, code, detail);

    private static ParseException FailAt(int position, string code, string detail) =>
        new(FormulaErrors.Syntax(code, detail, position + 1));

    private sealed class ParseException(Error error) : Exception(error.Message)
    {
        public Error Error { get; } = error;
    }
}
