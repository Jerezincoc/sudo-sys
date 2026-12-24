using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

/// <summary>Como o vínculo aparece numa das duas folhas comparadas.</summary>
public enum SideState
{
    Current,

    /// <summary>Há resultado gravado, mas os dados mudaram depois dele (ou a linha passou a ser impedida).</summary>
    Outdated,

    NotCalculated,

    OffPayroll,

    /// <summary>Desligado antes daquela competência.</summary>
    Terminated,

    /// <summary>Não estava admitido até aquela competência.</summary>
    Absent
}

public enum Membership
{
    Stayed,
    Entered,
    Left
}

/// <summary>O que se sabe do vínculo numa folha; <see cref="Stored"/> é o resultado gravado, se houver.</summary>
public sealed record ComparisonInput(
    LineSituation Situation, bool OffPayroll, CalculationData? Stored, bool Terminated = false);

/// <summary>Sem resultado gravado, os valores são nulos: nunca zero.</summary>
public sealed record ComparisonSide(
    SideState State, Money? Salary, bool MonthSalaryInformed, int? Dependents, Money? Net);

/// <summary>Atual menos anterior. <see cref="Percent"/> é nulo quando o anterior é zero.</summary>
public sealed record ComparisonDifference(Money Amount, decimal? Percent);

/// <summary>Um lançamento (tipo e descrição) que não é igual nas duas folhas; nulo é "não havia".</summary>
public sealed record EntryChange(
    string Type, string Description, Money? Before, Money? After, bool IncidencesChanged);

/// <summary>
/// A comparação de um vínculo. <see cref="Changed"/> é nulo quando não dá para afirmar: falta um resultado
/// ou o que não difere vem de um resultado desatualizado.
/// </summary>
public sealed record ComparisonLine(
    Guid EmploymentId, Membership Membership, bool? Changed, ComparisonSide Current, ComparisonSide Previous,
    ComparisonDifference? Salary, ComparisonDifference? Net, bool? DependentsChanged,
    IReadOnlyList<EntryChange> Entries);

public static class PayrollComparison
{
    /// <summary>Nulo entrada é "não admitido". Nulo na saída: o vínculo não está em nenhuma das duas folhas.</summary>
    public static ComparisonLine? Line(Guid employmentId, ComparisonInput? current, ComparisonInput? previous)
    {
        var now = Side(current);
        var before = Side(previous);
        var inNow = InPayroll(now.State);
        var inBefore = InPayroll(before.State);
        if (!inNow && !inBefore)
        {
            return null;
        }

        var membership = !inBefore ? Membership.Entered : !inNow ? Membership.Left : Membership.Stayed;
        if (membership != Membership.Stayed || current!.Stored is not { } data || previous!.Stored is not { } earlier)
        {
            return new ComparisonLine(
                employmentId, membership, membership == Membership.Stayed ? null : true, now, before,
                null, null, null, []);
        }

        var salary = Difference(data.Salary, earlier.Salary);
        var net = Difference(data.Totals.Net, earlier.Totals.Net);
        var dependents = data.Dependents != earlier.Dependents;
        var entries = Entries(earlier, data);
        var differs = salary.Amount != Money.Zero || net.Amount != Money.Zero || dependents || entries.Count > 0;
        bool? changed = differs ? true
            : now.State == SideState.Current && before.State == SideState.Current ? false
            : null;
        return new ComparisonLine(
            employmentId, membership, changed, now, before, salary, net, dependents, entries);
    }

    private static bool InPayroll(SideState state) =>
        state is not (SideState.Absent or SideState.OffPayroll or SideState.Terminated);

    private static ComparisonSide Side(ComparisonInput? input)
    {
        if (input is null)
        {
            return new ComparisonSide(SideState.Absent, null, false, null, null);
        }

        if (input.Terminated)
        {
            return new ComparisonSide(SideState.Terminated, null, false, null, null);
        }

        if (input.OffPayroll || input.Stored is not { } data)
        {
            return new ComparisonSide(
                input.OffPayroll ? SideState.OffPayroll : SideState.NotCalculated, null, false, null, null);
        }

        return new ComparisonSide(
            input.Situation == LineSituation.Current ? SideState.Current : SideState.Outdated,
            data.Salary, data.MonthSalaryInformed, data.Dependents, data.Totals.Net);
    }

    private static ComparisonDifference Difference(Money current, Money previous)
    {
        var amount = current - previous;
        return new ComparisonDifference(amount, previous == Money.Zero
            ? null
            : decimal.Round(amount.Amount / Math.Abs(previous.Amount) * 100, 2, MidpointRounding.AwayFromZero));
    }

    private static List<EntryChange> Entries(CalculationData previous, CalculationData current)
    {
        var before = ByName(previous);
        var after = ByName(current);
        return [.. before.Keys.Union(after.Keys)
            .OrderBy(key => key.Kind == "earning" ? 0 : 1)
            .ThenBy(key => key.Description, StringComparer.Ordinal)
            .Select(key => (Key: key, Old: before.GetValueOrDefault(key), New: after.GetValueOrDefault(key)))
            .Where(pair => pair.Old is null || pair.New is null || !pair.Old.SequenceEqual(pair.New))
            .Select(pair => new EntryChange(
                pair.Key.Kind, pair.Key.Description, Sum(pair.Old), Sum(pair.New),
                pair.Old is not null && pair.New is not null
                && !Incidences(pair.Old).SequenceEqual(Incidences(pair.New))))];
    }

    // Lançamentos repetidos com a mesma descrição são comparados juntos, em qualquer ordem.
    private static Dictionary<(string Kind, string Description), List<CalculationLine>> ByName(CalculationData data) =>
        data.Lines.Where(line => line.Kind is "earning" or "deduction")
            .GroupBy(line => (line.Kind, Description: line.Description ?? string.Empty))
            .ToDictionary(group => group.Key, group => group
                .OrderBy(line => line.Amount.Amount).ThenBy(line => line.Inss).ThenBy(line => line.Irrf)
                .ThenBy(line => line.Fgts).ToList());

    private static Money? Sum(List<CalculationLine>? lines) =>
        lines?.Aggregate(Money.Zero, (sum, line) => sum + line.Amount);

    private static IEnumerable<(bool?, bool?, bool?)> Incidences(List<CalculationLine> lines) =>
        lines.Select(line => (line.Inss, line.Irrf, line.Fgts)).Distinct().Order();
}
