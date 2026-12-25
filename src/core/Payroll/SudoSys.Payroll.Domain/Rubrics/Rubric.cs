using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>Tipo da rubrica, na mesma divisão do <c>tpRubr</c> do eSocial.</summary>
public enum RubricType
{
    Earning = 1,
    Deduction = 2,
    Informative = 3,
    InformativeDeduction = 4,
}

/// <summary>O que o usuário digita no movimento.</summary>
public enum RubricInput
{
    /// <summary>Nada: a fórmula tira tudo do cadastro e da folha.</summary>
    Automatic,
    Hours,
    Days,
    Value,
}

public enum RubricClass
{
    Salary,
    Overtime,
    Additional,
    Bonus,
    Benefit,
    Absence,
    Advance,
    Vacation,
    ThirteenthSalary,
    Termination,
    Tax,
    Other,
}

/// <summary>
/// Como a rubrica entra na média de férias: pelo valor pago ou pela quantidade (horas ou dias), que depois é
/// multiplicada pelo valor atual.
/// </summary>
public enum AverageBasis
{
    None,
    Value,
    Reference,
}

/// <summary>Cadastro como chega de fora; nada tem valor presumido.</summary>
public sealed record RubricData(
    string? Name, RubricType? Type, RubricInput? Input, RubricClass? Class, string? Nature, decimal? Factor,
    string? Formula, bool? Inss, bool? Irrf, bool? Fgts, AverageBasis? VacationAverage);

/// <summary>Uma definição de rubrica já validada (PD-005).</summary>
public sealed record RubricDefinition(
    string Name, RubricType Type, RubricInput Input, RubricClass Class, string? Nature, decimal Factor,
    Formula Formula, bool Inss, bool Irrf, bool Fgts, AverageBasis VacationAverage);

public sealed partial class Rubric
{
    public const int MaxCode = 999_999;
    public const int MaxNameLength = 100;
    private const decimal MaxFactor = 100_000m;

    public static Result<RubricDefinition> Define(RubricData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var name = string.Concat((data.Name ?? string.Empty).Where(c => !char.IsControl(c))).Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            return Fail("name_invalid", "The rubric needs a name of up to 100 characters.");
        }

        if (data.Type is not { } type || !Enum.IsDefined(type))
        {
            return Fail("type_invalid", "Say if the rubric is an earning, a deduction or informative.");
        }

        if (data.Input is not { } input || !Enum.IsDefined(input))
        {
            return Fail("input_invalid", "Say what is typed: hours, days, a value or nothing.");
        }

        if (data.Class is not { } rubricClass || !Enum.IsDefined(rubricClass))
        {
            return Fail("class_invalid", "Choose a classification.");
        }

        // Natureza da Tabela 03 do eSocial: quatro dígitos, sem conferir contra a lista oficial.
        var nature = string.IsNullOrWhiteSpace(data.Nature) ? null : data.Nature.Trim();
        if (nature is not null && (nature.Length != 4 || !nature.All(char.IsAsciiDigit)))
        {
            return Fail("nature_invalid", "The eSocial nature has four digits.");
        }

        var factor = data.Factor ?? 1m;
        if (factor is < 0 or > MaxFactor || decimal.Round(factor, 6) != factor)
        {
            return Fail("factor_invalid", "The factor is between 0 and 100000, with at most six decimals.");
        }

        if (data.Inss is not { } inss || data.Irrf is not { } irrf || data.Fgts is not { } fgts)
        {
            return Fail("incidences_required", "Say whether the rubric counts for INSS, IRRF and FGTS.");
        }

        var informative = type is RubricType.Informative or RubricType.InformativeDeduction;
        if (informative && (inss || irrf || fgts))
        {
            return Fail("informative_incidence", "Informative rubrics do not count for INSS, IRRF or FGTS.");
        }

        if (data.VacationAverage is not { } average || !Enum.IsDefined(average))
        {
            return Fail("average_required", "Say whether the rubric counts for the vacation average.");
        }

        if (average != AverageBasis.None && type != RubricType.Earning)
        {
            return Fail("average_not_earning", "Only earnings count for the vacation average.");
        }

        if (average == AverageBasis.Reference && input is not (RubricInput.Hours or RubricInput.Days))
        {
            return Fail("average_without_reference", "Averaging quantities needs a rubric typed in hours or days.");
        }

        var parsed = Formula.Parse(data.Formula);
        if (parsed.IsFailure)
        {
            return Result.Failure<RubricDefinition>(parsed.Error);
        }

        var formula = parsed.Value;
        // Presumir 1 pagaria a hora extra sem o adicional.
        if (data.Factor is null && formula.Variables.Contains(Variables.Fator))
        {
            return Fail("factor_required", "The formula uses FATOR: inform the factor.");
        }

        if (formula.Variables.Contains(Variables.Ref) && input is not (RubricInput.Hours or RubricInput.Days))
        {
            return Fail("ref_without_input", "REF needs a rubric typed in hours or days.");
        }

        if (formula.Variables.Contains(Variables.Valor) && input != RubricInput.Value)
        {
            return Fail("value_without_input", "VALOR needs a rubric typed as a value.");
        }

        return Result.Success(new RubricDefinition(
            name, type, input, rubricClass, nature, factor, formula, inss, irrf, fgts, average));
    }

    private static Result<RubricDefinition> Fail(string code, string message) =>
        Result.Failure<RubricDefinition>(new Error($"payroll.rubric.{code}", message));
}
