using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Runs;

public enum EntryType
{
    Earning,
    Deduction
}

/// <summary>Lançamento como chega de fora; nada tem valor presumido.</summary>
public sealed record EntryData(
    string? Description, EntryType? Type, decimal Amount, bool? Inss, bool? Irrf, bool? Fgts);

public sealed record MovementData(
    int? Dependents,
    decimal? MonthSalary,
    string? MonthSalaryReason,
    bool? OffPayroll,
    string? OffPayrollReason,
    IReadOnlyList<EntryData>? Entries);

/// <summary>O valor é sempre positivo; o tipo diz se soma ou desconta. Incidências são explícitas (PD-005).</summary>
public sealed record EntryContent(
    string Description, EntryType Type, Money Amount, bool Inss, bool Irrf, bool Fgts);

/// <summary>Os fatos da competência para um vínculo, já validados.</summary>
public sealed record MovementContent
{
    public const int MaxDependents = 99;
    public const int MaxEntries = 100;
    public const int MaxTextLength = 200;
    public const int MaxDescriptionLength = 100;

    private const decimal MaxAmount = 999_999_999.99m;

    internal MovementContent(
        int dependents, Money? monthSalary, string? monthSalaryReason, bool offPayroll, string? offPayrollReason,
        IReadOnlyList<EntryContent> entries)
    {
        Dependents = dependents;
        MonthSalary = monthSalary;
        MonthSalaryReason = monthSalaryReason;
        OffPayroll = offPayroll;
        OffPayrollReason = offPayrollReason;
        Entries = entries;
    }

    public int Dependents { get; }

    /// <summary>Salário informado para o mês, no lugar do cadastrado (ex.: admissão no meio do mês).</summary>
    public Money? MonthSalary { get; }

    public string? MonthSalaryReason { get; }

    public bool OffPayroll { get; }

    public string? OffPayrollReason { get; }

    public IReadOnlyList<EntryContent> Entries { get; }

    /// <summary>O que vale antes de alguém tocar no vínculo.</summary>
    public static MovementContent Initial(int dependents) => new(dependents, null, null, false, null, []);

    public static Result<MovementContent> Create(MovementData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Dependents is not (>= 0 and <= MaxDependents))
        {
            return Fail("dependents_invalid", "Dependents must be between 0 and 99.");
        }

        if (data.MonthSalary is { } salary && !IsAmount(salary))
        {
            return Fail("month_salary_invalid", "Month salary must be positive, with at most two decimals.");
        }

        var salaryReason = Clean(data.MonthSalaryReason);
        if (data.MonthSalary is null && salaryReason is not null)
        {
            return Fail("month_salary_reason_unexpected", "A justification needs a month salary.");
        }

        if (data.MonthSalary is not null && salaryReason is not { Length: <= MaxTextLength })
        {
            return Fail("month_salary_reason_invalid", "The month salary needs a justification of up to 200 characters.");
        }

        if (data.OffPayroll is not { } offPayroll)
        {
            return Fail("off_payroll_required", "Say whether the employee is off the payroll.");
        }

        var offReason = Clean(data.OffPayrollReason);
        if (!offPayroll && offReason is not null)
        {
            return Fail("off_payroll_reason_unexpected", "The reason only applies to employees off the payroll.");
        }

        if (offPayroll && offReason is not { Length: <= MaxTextLength })
        {
            return Fail("off_payroll_reason_invalid", "Being off the payroll needs a reason of up to 200 characters.");
        }

        if (data.Entries is null)
        {
            return Fail("entries_required", "Send the list of entries, even if empty.");
        }

        if (data.Entries.Count > MaxEntries)
        {
            return Fail("too_many_entries", "At most 100 entries per employee.");
        }

        var entries = new List<EntryContent>(data.Entries.Count);
        foreach (var entry in data.Entries)
        {
            var description = Clean(entry?.Description);
            if (description is not { Length: <= MaxDescriptionLength })
            {
                return Fail("entry.description_invalid", "Each entry needs a description of up to 100 characters.");
            }

            if (entry!.Type is not { } type || !Enum.IsDefined(type))
            {
                return Fail("entry.type_invalid", "Each entry is an earning or a deduction.");
            }

            if (!IsAmount(entry.Amount))
            {
                return Fail("entry.amount_invalid", "Entry amounts are positive, with at most two decimals.");
            }

            if (entry is not { Inss: { } inss, Irrf: { } irrf, Fgts: { } fgts })
            {
                return Fail("entry.incidences_required", "Say whether each entry counts for INSS, IRRF and FGTS.");
            }

            entries.Add(new EntryContent(description, type, new Money(entry.Amount), inss, irrf, fgts));
        }

        return Result.Success(new MovementContent(
            data.Dependents.Value,
            data.MonthSalary is { } value ? new Money(value) : null,
            salaryReason,
            offPayroll,
            offReason,
            entries));
    }

    public bool Equals(MovementContent? other) =>
        other is not null
        && (Dependents, MonthSalary, MonthSalaryReason, OffPayroll, OffPayrollReason)
            == (other.Dependents, other.MonthSalary, other.MonthSalaryReason, other.OffPayroll, other.OffPayrollReason)
        && Entries.SequenceEqual(other.Entries);

    public override int GetHashCode() => HashCode.Combine(Dependents, MonthSalary, OffPayroll, Entries.Count);

    private static bool IsAmount(decimal amount) =>
        amount > 0 && amount <= MaxAmount && decimal.Round(amount, 2) == amount;

    // Caractere de controle não se digita num campo de uma linha, e o nulo o banco recusa (erro 500).
    private static string? Clean(string? text)
    {
        var clean = string.Concat((text ?? string.Empty).Where(character => !char.IsControl(character))).Trim();
        return clean.Length == 0 ? null : clean;
    }

    private static Result<MovementContent> Fail(string code, string message) =>
        Result.Failure<MovementContent>(new Error($"payroll.movement.{code}", message));
}
