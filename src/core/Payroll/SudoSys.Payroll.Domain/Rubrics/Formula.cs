using System.Globalization;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>Valores que a fórmula consulta. Só o que ela usa é pedido.</summary>
public interface IFormulaScope
{
    /// <summary>Nulo quando o valor não está disponível para este empregado.</summary>
    decimal? Variable(string name);

    /// <summary><c>V(código)</c>: valor de outra rubrica na mesma folha.</summary>
    decimal RubricValue(int code);

    /// <summary><c>R(código)</c>: referência (horas ou dias) de outra rubrica.</summary>
    decimal RubricReference(int code);
}

/// <summary>
/// Expressão já validada (OD-019): aritmética em <see cref="decimal"/> sobre um conjunto fechado de siglas e
/// funções. Não há reflexão, acesso a dados, relógio nem código arbitrário.
/// </summary>
public sealed class Formula
{
    /// <summary>Sobe quando a gramática ou a avaliação mudar de um jeito que altere um resultado.</summary>
    public const int GrammarVersion = 1;

    public const int MaxLength = 500;

    private readonly Node _root;

    internal Formula(Node root)
    {
        _root = root;
        var variables = new SortedSet<string>(StringComparer.Ordinal);
        var values = new SortedSet<int>();
        var references = new SortedSet<int>();
        root.Collect(variables, values, references);
        Variables = variables;
        ValueCodes = values;
        ReferenceCodes = references;
        Text = root.Print();
    }

    /// <summary>A única forma canônica da expressão (PD-007).</summary>
    public string Text { get; }

    /// <summary>Todas as siglas citadas, inclusive nos dois ramos de um <c>SE</c>.</summary>
    public IReadOnlySet<string> Variables { get; }

    public IReadOnlySet<int> ValueCodes { get; }

    public IReadOnlySet<int> ReferenceCodes { get; }

    public static Result<Formula> Parse(string? text) => FormulaParser.Parse(text);

    /// <summary>O resultado não é arredondado.</summary>
    public Result<decimal> Evaluate(IFormulaScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        try
        {
            return Result.Success(_root.Evaluate(scope));
        }
        catch (DivideByZeroException)
        {
            return Result.Failure<decimal>(FormulaErrors.DivisionByZero);
        }
        catch (OverflowException)
        {
            return Result.Failure<decimal>(FormulaErrors.Overflow);
        }
        catch (MissingVariableException missing)
        {
            return Result.Failure<decimal>(FormulaErrors.Unavailable(missing.Message));
        }
    }

    public override string ToString() => Text;

    private sealed class MissingVariableException(string name) : Exception(name);

    // Precedência para imprimir só os parênteses necessários.
    internal abstract record Node(int Precedence)
    {
        public abstract decimal Evaluate(IFormulaScope scope);

        public abstract string Print();

        // Abstrato de propósito: um nó que esquecesse os filhos esconderia dependências e ciclos.
        public abstract void Collect(ISet<string> variables, ISet<int> values, ISet<int> references);

        protected string Child(Node child, bool right = false) =>
            child.Precedence < Precedence || (right && child.Precedence == Precedence)
                ? $"({child.Print()})"
                : child.Print();
    }

    internal sealed record Number(decimal Value) : Node(4)
    {
        public override decimal Evaluate(IFormulaScope scope) => Value;

        public override string Print() => Value.ToString(CultureInfo.InvariantCulture).Replace('.', ',');

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references)
        {
        }
    }

    internal sealed record Variable(string Name) : Node(4)
    {
        public override decimal Evaluate(IFormulaScope scope) =>
            scope.Variable(Name) ?? throw new MissingVariableException(Name);

        public override string Print() => Name;

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references) =>
            variables.Add(Name);
    }

    internal sealed record Rubric(bool Reference, int Code) : Node(4)
    {
        public override decimal Evaluate(IFormulaScope scope) =>
            Reference ? scope.RubricReference(Code) : scope.RubricValue(Code);

        public override string Print() =>
            string.Create(CultureInfo.InvariantCulture, $"{(Reference ? 'R' : 'V')}({Code})");

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references) =>
            (Reference ? references : values).Add(Code);
    }

    internal sealed record Negate(Node Operand) : Node(3)
    {
        public override decimal Evaluate(IFormulaScope scope) => -Operand.Evaluate(scope);

        public override string Print() => "-" + Child(Operand);

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references) =>
            Operand.Collect(variables, values, references);
    }

    internal sealed record Binary(char Operator, Node Left, Node Right) : Node(Operator is '+' or '-' ? 1 : 2)
    {
        public override decimal Evaluate(IFormulaScope scope)
        {
            var left = Left.Evaluate(scope);
            var right = Right.Evaluate(scope);
            return Operator switch
            {
                '+' => left + right,
                '-' => left - right,
                '*' => left * right,
                _ => left / right,
            };
        }

        public override string Print() => $"{Child(Left)}{Operator}{Child(Right, right: true)}";

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references)
        {
            Left.Collect(variables, values, references);
            Right.Collect(variables, values, references);
        }
    }

    /// <summary>Só aparece como primeiro argumento de <c>SE</c>.</summary>
    internal sealed record Comparison(string Operator, Node Left, Node Right) : Node(0)
    {
        public override decimal Evaluate(IFormulaScope scope)
        {
            var order = Left.Evaluate(scope).CompareTo(Right.Evaluate(scope));
            var holds = Operator switch
            {
                "=" => order == 0,
                "<>" => order != 0,
                "<" => order < 0,
                "<=" => order <= 0,
                ">" => order > 0,
                _ => order >= 0,
            };
            return holds ? 1 : 0;
        }

        public override string Print() => $"{Left.Print()}{Operator}{Right.Print()}";

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references)
        {
            Left.Collect(variables, values, references);
            Right.Collect(variables, values, references);
        }
    }

    internal sealed record Call(string Function, IReadOnlyList<Node> Arguments) : Node(4)
    {
        public override decimal Evaluate(IFormulaScope scope) => Function switch
        {
            // Só o ramo escolhido é avaliado: SE(HM>0;SC/HM;0) não divide por zero.
            "SE" => Arguments[0].Evaluate(scope) != 0 ? Arguments[1].Evaluate(scope) : Arguments[2].Evaluate(scope),
            "MIN" => Arguments.Min(argument => argument.Evaluate(scope)),
            "MAX" => Arguments.Max(argument => argument.Evaluate(scope)),
            "ABS" => Math.Abs(Arguments[0].Evaluate(scope)),
            "ARRED" => Math.Round(Arguments[0].Evaluate(scope), Places, MidpointRounding.AwayFromZero),
            _ => Math.Round(Arguments[0].Evaluate(scope), Places, MidpointRounding.ToZero),
        };

        private int Places => (int)((Number)Arguments[1]).Value;

        public override string Print() => $"{Function}({string.Join(';', Arguments.Select(a => a.Print()))})";

        public override void Collect(ISet<string> variables, ISet<int> values, ISet<int> references)
        {
            foreach (var argument in Arguments)
            {
                argument.Collect(variables, values, references);
            }
        }
    }
}
