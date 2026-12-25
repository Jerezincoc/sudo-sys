using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>
/// Os fatos do empregado na competência. Nulo significa "não informado": só impede quem usar a sigla.
/// </summary>
public sealed record RubricContext(
    Money MonthSalary,
    Money ContractSalary,
    int Dependents,
    int DaysInMonth,
    decimal? MonthlyHours = null,
    Money? MinimumWage = null,
    int? WorkingDays = null,
    int? RestDays = null);

/// <summary>
/// Os tributos, fornecidos por quem chama a partir das tabelas vigentes: o motor não conhece tabela legal.
/// </summary>
public interface ITaxRules
{
    Result<Money> Inss(Money incomeBase);

    Result<Money> Irrf(Money taxableIncome, Money inss);

    Result<Money> Fgts(Money incomeBase);
}

/// <summary>Uma rubrica lançada para o empregado; a automática vai com zeros.</summary>
public sealed record RubricLaunch(int Code, decimal Reference = 0, decimal Value = 0);

/// <summary>
/// Linha calculada com o que explica o número (OD-020). Valor zero fica na memória; quem apresenta omite
/// do holerite.
/// </summary>
public sealed record RubricLine(
    int Code, RubricDefinition Rubric, decimal Reference, Money Amount, string Formula,
    IReadOnlyDictionary<string, decimal> Inputs);

public sealed record RubricResult(
    IReadOnlyList<RubricLine> Lines, Money Earnings, Money Deductions, Money InssBase, Money Inss,
    Money IrrfBase, Money Irrf, Money FgtsBase, Money Fgts, Money Net);

/// <summary>
/// Calcula o salário mais as rubricas lançadas. O salário do mês é uma parcela fixa que entra nas três
/// bases; INSS, IRRF e FGTS são nós do grafo, resolvidos na ordem que as fórmulas exigirem.
/// </summary>
public static class RubricEngine
{
    private const decimal MaxAmount = 999_999_999.99m;

    public static Result<RubricResult> Calculate(
        RubricContext context,
        IReadOnlyDictionary<int, RubricDefinition> catalog,
        IReadOnlyList<RubricLaunch> launches,
        ITaxRules taxes,
        RoundingPolicy rounding)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(launches);
        ArgumentNullException.ThrowIfNull(taxes);
        ArgumentNullException.ThrowIfNull(rounding);

        foreach (var launch in launches)
        {
            if (!catalog.ContainsKey(launch.Code))
            {
                return Fail("unknown", $"Rubric {launch.Code} does not exist in this competence.");
            }

            if (launch.Reference < 0 || launch.Value < 0)
            {
                return Fail("input_negative", $"Rubric {launch.Code}: what is typed cannot be negative.");
            }

            var input = catalog[launch.Code].Input;
            if ((launch.Reference != 0 && input is not (RubricInput.Hours or RubricInput.Days))
                || (launch.Value != 0 && input != RubricInput.Value))
            {
                return Fail("input_mismatch", $"Rubric {launch.Code} is not typed this way in this competence.");
            }
        }

        var launched = launches.Select(launch => launch.Code).Distinct()
            .ToDictionary(code => code, code => catalog[code]);
        var (order, cycle) = CalculationOrder.Resolve(launched);
        if (cycle is not null)
        {
            return Result.Failure<RubricResult>(RubricCatalog.Cycle(cycle));
        }

        var state = new State(context, launches, launched);
        foreach (var node in order)
        {
            var step = node switch
            {
                Variables.Tp => state.Total(Variables.Tp, context.MonthSalary + state.Sum(RubricType.Earning)),
                Variables.Td => state.Total(
                    Variables.Td, state.Sum(RubricType.Deduction) + state[Variables.Inss] + state[Variables.Irrf]),
                Variables.Binss => state.Base(Variables.Binss, r => r.Inss),
                Variables.Birrf => state.Base(Variables.Birrf, r => r.Irrf),
                Variables.Bfgts => state.Base(Variables.Bfgts, r => r.Fgts),
                Variables.Inss => state.Tax(Variables.Inss, taxes.Inss(state[Variables.Binss])),
                Variables.Irrf => state.Tax(
                    Variables.Irrf, taxes.Irrf(state[Variables.Birrf], state[Variables.Inss])),
                Variables.Fgts => state.Tax(Variables.Fgts, taxes.Fgts(state[Variables.Bfgts])),
                Variables.Liq => state.Total(Variables.Liq, state[Variables.Tp] - state[Variables.Td]),
                _ => state.Compute(int.Parse(node, System.Globalization.CultureInfo.InvariantCulture), rounding),
            };
            if (step.IsFailure)
            {
                return Result.Failure<RubricResult>(step.Error);
            }
        }

        return Result.Success(new RubricResult(
            state.Lines(),
            state[Variables.Tp], state[Variables.Td],
            state[Variables.Binss], state[Variables.Inss],
            state[Variables.Birrf], state[Variables.Irrf],
            state[Variables.Bfgts], state[Variables.Fgts],
            state[Variables.Liq]));
    }

    private static Result<RubricResult> Fail(string code, string message) =>
        Result.Failure<RubricResult>(new Error($"payroll.rubric.{code}", message));

    private sealed class State(
        RubricContext context,
        IReadOnlyList<RubricLaunch> launches,
        IReadOnlyDictionary<int, RubricDefinition> rubrics)
    {
        private readonly Dictionary<string, Money> _totals = new(StringComparer.Ordinal);
        private readonly Dictionary<int, List<RubricLine>> _lines = [];

        public Money this[string total] => _totals[total];

        public Result Total(string name, Money value)
        {
            _totals[name] = value;
            return Result.Success();
        }

        public Result Tax(string name, Result<Money> value) =>
            value.IsSuccess ? Total(name, value.Value) : Result.Failure(value.Error);

        // Zerar uma base negativa em silêncio esconderia um lançamento errado.
        public Result Base(string name, Func<RubricDefinition, bool> counts)
        {
            var total = context.MonthSalary
                + Sum(r => r.Type == RubricType.Earning && counts(r))
                - Sum(r => r.Type == RubricType.Deduction && counts(r));
            return total < Money.Zero
                ? Result.Failure(new Error(
                    $"payroll.{name[1..].ToLowerInvariant()}_base_negative", $"Deductions make {name} negative."))
                : Total(name, total);
        }

        public Money Sum(RubricType type) => Sum(r => r.Type == type);

        public Result Compute(int code, RoundingPolicy rounding)
        {
            var rubric = rubrics[code];
            var lines = new List<RubricLine>();
            foreach (var launch in launches.Where(l => l.Code == code))
            {
                var scope = new Scope(this, context, rubric, launch);
                var value = rubric.Formula.Evaluate(scope);
                if (value.IsFailure)
                {
                    return Result.Failure(new Error(value.Error.Code, $"Rubric {code}: {value.Error.Message}"));
                }

                // Acima disto não é salário, e a soma dos totais poderia estourar.
                if (Math.Abs(value.Value) > MaxAmount)
                {
                    return Result.Failure(new Error(
                        FormulaErrors.Overflow.Code, $"Rubric {code}: {FormulaErrors.Overflow.Message}"));
                }

                var amount = rounding.Apply(new Money(value.Value));
                if (amount < Money.Zero && rubric.Type is RubricType.Earning or RubricType.Deduction)
                {
                    return Result.Failure(new Error(
                        "payroll.rubric.negative_result", $"Rubric {code} resulted in a negative value."));
                }

                lines.Add(new RubricLine(code, rubric, launch.Reference, amount, rubric.Formula.Text, scope.Used));
            }

            _lines[code] = lines;
            return Result.Success();
        }

        public IReadOnlyList<RubricLine> Lines() =>
            [.. _lines.OrderBy(pair => pair.Key).SelectMany(pair => pair.Value)];

        public Money Value(int code) => _lines.TryGetValue(code, out var lines)
            ? lines.Aggregate(Money.Zero, (sum, line) => sum + line.Amount)
            : Money.Zero;

        public decimal Reference(int code) => launches.Where(l => l.Code == code).Sum(l => l.Reference);

        private Money Sum(Func<RubricDefinition, bool> matches) => rubrics
            .Where(pair => matches(pair.Value))
            .Aggregate(Money.Zero, (sum, pair) => sum + Value(pair.Key));
    }

    private sealed class Scope(State state, RubricContext context, RubricDefinition rubric, RubricLaunch launch)
        : IFormulaScope
    {
        private readonly Dictionary<string, decimal> _used = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, decimal> Used => _used;

        public decimal? Variable(string name)
        {
            var value = name switch
            {
                Variables.Sb => context.MonthSalary.Amount,
                Variables.Sc => context.ContractSalary.Amount,
                // Sem arredondar: só o resultado da rubrica é arredondado.
                Variables.Sh => context.MonthlyHours is > 0 and var hours ? context.ContractSalary.Amount / hours : null,
                Variables.Sd => context.ContractSalary.Amount / 30m,
                Variables.Sm => context.MinimumWage?.Amount,
                Variables.Hm => context.MonthlyHours,
                Variables.Dm => context.DaysInMonth,
                Variables.Du => context.WorkingDays,
                Variables.Dr => context.RestDays,
                Variables.Dep => context.Dependents,
                Variables.Ref => launch.Reference,
                Variables.Valor => launch.Value,
                Variables.Fator => rubric.Factor,
                _ => (decimal?)state[name].Amount,
            };
            if (value is { } known)
            {
                _used[name] = known;
            }

            return value;
        }

        public decimal RubricValue(int code) => _used[$"V({code})"] = state.Value(code).Amount;

        public decimal RubricReference(int code) => _used[$"R({code})"] = state.Reference(code);
    }
}
