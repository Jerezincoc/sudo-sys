using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PayrollComparisonTests
{
    private static readonly Guid Employee = Guid.NewGuid();

    [Fact]
    public void ComparaSalarioDependentesLancamentosELiquido()
    {
        var line = Compare(
            Side(LineSituation.Current, Data(3300m, 3000m, dependents: 2,
                Entry("earning", "Hora extra", 150m), Entry("earning", "Bônus", 90m))),
            Side(LineSituation.Current, Data(3000m, 2500m, dependents: 1,
                Entry("earning", "Hora extra", 100m), Entry("deduction", "Vale", 50m))))!;

        Assert.Equal((Membership.Stayed, true, true), (line.Membership, line.Changed, line.DependentsChanged));
        Assert.Equal((new Money(300m), 10m), (line.Salary!.Amount, line.Salary.Percent));
        Assert.Equal((new Money(500m), 20m), (line.Net!.Amount, line.Net.Percent));
        Assert.Equal(
            [
                new EntryChange("earning", "Bônus", null, new Money(90m), false),
                new EntryChange("earning", "Hora extra", new Money(100m), new Money(150m), false),
                new EntryChange("deduction", "Vale", new Money(50m), null, false)
            ],
            line.Entries);
    }

    [Fact]
    public void SemDiferencaNaoMudouEIncidenciaTrocadaMudou()
    {
        var same = Data(3000m, 2500m, 0, Entry("earning", "Hora extra", 100m));
        var other = Data(3000m, 2500m, 0, Entry("earning", "Hora extra", 100m, fgts: false));

        var equal = Compare(Side(LineSituation.Current, same), Side(LineSituation.Current, same))!;
        var incidence = Compare(Side(LineSituation.Current, other), Side(LineSituation.Current, same))!;

        Assert.False(equal.Changed);
        Assert.Empty(equal.Entries);
        Assert.Equal((new Money(0m), 0m), (equal.Net!.Amount, equal.Net.Percent));
        Assert.True(incidence.Changed);
        Assert.True(Assert.Single(incidence.Entries).IncidencesChanged);
    }

    [Fact]
    public void EntrouESaiuNaoTemDiferencaInventada()
    {
        var data = Data(3000m, 2500m, 0);

        var entered = Compare(Side(LineSituation.Current, data), null)!;
        var back = Compare(Side(LineSituation.Current, data), Off())!;
        var left = Compare(Off(), Side(LineSituation.Current, data))!;

        Assert.Equal((Membership.Entered, SideState.Absent), (entered.Membership, entered.Previous.State));
        Assert.Equal((Membership.Entered, SideState.OffPayroll), (back.Membership, back.Previous.State));
        Assert.Equal((Membership.Left, SideState.OffPayroll), (left.Membership, left.Current.State));
        foreach (var line in new[] { entered, back, left })
        {
            Assert.True(line.Changed);
            Assert.Null(line.Net);
            Assert.Null(line.Salary);
            Assert.Null(line.DependentsChanged);
        }

        Assert.Null(entered.Previous.Net);
    }

    [Fact]
    public void ForaNasDuasNaoApareceENaoCalculadoNaoViraZero()
    {
        var data = Data(3000m, 2500m, 0);

        var line = Compare(Side(LineSituation.Current, data), Side(LineSituation.NotCalculated, null))!;

        Assert.Null(Compare(Off(), Off()));
        Assert.Null(Compare(Off(), null));
        Assert.Equal((SideState.NotCalculated, (Money?)null), (line.Previous.State, line.Previous.Net));
        Assert.Null(line.Changed);
        Assert.Null(line.Net);
        Assert.Empty(line.Entries);
    }

    [Fact]
    public void DesatualizadoEDitoENaoAfirmaQueNadaMudou()
    {
        var data = Data(3000m, 2500m, 0);

        var stale = Compare(Side(LineSituation.Current, data), Side(LineSituation.Outdated, data))!;
        var blocked = Compare(Side(LineSituation.Blocked, data), Side(LineSituation.Current, data))!;

        Assert.Equal((SideState.Outdated, (bool?)null), (stale.Previous.State, stale.Changed));
        Assert.Equal((SideState.Blocked, (bool?)null), (blocked.Current.State, blocked.Changed));
    }

    [Fact]
    public void LinhaImpedidaNaoMostraOResultadoGravadoNemDiferenca()
    {
        var line = Compare(
            Side(LineSituation.Blocked, Data(3000m, 2500m, 1, Entry("earning", "Vale", 10m))),
            Side(LineSituation.Current, Data(2000m, 1500m, 0)))!;
        var never = Compare(Side(LineSituation.Blocked, null), Side(LineSituation.Blocked, null))!;

        Assert.Equal(
            new ComparisonSide(SideState.Blocked, null, false, null, null), line.Current);
        Assert.Equal((Membership.Stayed, (bool?)null), (line.Membership, line.Changed));
        Assert.Null(line.Net);
        Assert.Null(line.Salary);
        Assert.Null(line.DependentsChanged);
        Assert.Empty(line.Entries);
        Assert.Equal((SideState.Blocked, SideState.Blocked), (never.Current.State, never.Previous.State));
    }

    [Fact]
    public void LancamentosRepetidosSaoComparadosPelaSomaDeCadaIncidencia()
    {
        var split = Data(3000m, 2500m, 0, Entry("earning", "Hora extra", 100m), Entry("earning", "Hora extra", 100m));
        var joined = Data(3000m, 2500m, 0, Entry("earning", "Hora extra", 200m));
        var moved = Data(3000m, 2500m, 0,
            Entry("earning", "Hora extra", 100m), Entry("earning", "Hora extra", 100m, fgts: false));

        var same = Compare(Side(LineSituation.Current, joined), Side(LineSituation.Current, split))!;
        var other = Compare(Side(LineSituation.Current, moved), Side(LineSituation.Current, split))!;

        Assert.False(same.Changed);
        Assert.Empty(same.Entries);
        Assert.Equal(
            new EntryChange("earning", "Hora extra", new Money(200m), new Money(200m), true),
            Assert.Single(other.Entries));
    }

    [Fact]
    public void PercentualNaoExisteSobreZero()
    {
        var line = Compare(
            Side(LineSituation.Current, Data(3000m, 100m, 0)), Side(LineSituation.Current, Data(3000m, 0m, 0)))!;

        Assert.Equal((new Money(100m), (decimal?)null), (line.Net!.Amount, line.Net.Percent));
    }

    private static ComparisonLine? Compare(ComparisonInput? current, ComparisonInput? previous) =>
        PayrollComparison.Line(Employee, current, previous);

    private static ComparisonInput Side(LineSituation situation, CalculationData? data) => new(situation, false, data);

    private static ComparisonInput Off() => new(LineSituation.NotCalculated, true, null);

    private static CalculationLine Entry(string kind, string description, decimal amount, bool fgts = true) =>
        new(kind, description, new Money(amount), true, true, fgts);

    private static CalculationData Data(decimal salary, decimal net, int dependents, params CalculationLine[] entries) =>
        new("x", new Money(salary), false, dependents, Competencia.Create(2026, 1).Value, new DateOnly(2025, 1, 1), 2,
            MidpointRounding.ToEven, "1", false,
            new CalculationTotals(
                new Money(salary), Money.Zero, Money.Zero, Money.Zero, new Money(net), Money.Zero),
            Money.Zero, Money.Zero, Money.Zero, [],
            [new("salary", null, new Money(salary), null, null, null), .. entries], []);
}
