using SudoSys.Payroll.Domain.Runs;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.Payroll.Domain.Tests;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application.Tests;

public class PayrollEvaluatorTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly CompanyId Company = CompanyId.New();
    private static readonly LegalTables Tables = new(OfficialTables.All, []);
    private static readonly MovementContent Nothing = MovementContent.Initial(0);

    [Fact]
    public void NoMesDaSaidaERescisaoSemValoresEDepoisEImpedido()
    {
        var subject = Subject(6000m);
        var informed = MovementContent.Create(new(0, 3000m, "Meio mês", false, null, [])).Value;
        var off = MovementContent.Create(new(0, null, null, true, "Desligado", [])).Value;
        var lastDay = new DateOnly(2026, 1, 31);

        foreach (var content in new[] { informed, off })
        {
            var exit = Evaluate(subject with { TerminationDate = lastDay }, content);
            Assert.Equal((true, false, null, null), (exit.Termination, exit.OffPayroll, exit.Impediment, exit.Calculation));
        }

        var after = Evaluate(subject with { TerminationDate = new DateOnly(2025, 12, 31) }, informed);
        var later = Evaluate(subject with { TerminationDate = lastDay.AddDays(1) }, Nothing);

        Assert.Equal((false, "payroll.employment_terminated"), (after.Termination, after.Impediment));
        // Um desligamento posterior não muda a folha: a impressão digital é a de quem segue ativo.
        Assert.Equal(Data(Evaluate(subject, Nothing)).Fingerprint, Data(later).Fingerprint);
    }

    [Fact]
    public void CalculaComOSalarioVigenteEGuardaAsEntradas()
    {
        var data = Data(Evaluate(Subject(6000m), Nothing));

        Assert.Equal((6000m, false, 0), (data.Salary.Amount, data.MonthSalaryInformed, data.Dependents));
        Assert.Equal(
            (6000m, 1026.61m, 641.51m, 385.10m, 4973.39m, 480m),
            (data.Totals.Earnings.Amount, data.Totals.Deductions.Amount, data.Totals.Inss.Amount,
                data.Totals.Irrf.Amount, data.Totals.Net.Amount, data.Totals.Fgts.Amount));
        Assert.Equal((2, MidpointRounding.AwayFromZero), (data.RoundingDecimals, data.RoundingMode));
        Assert.NotEmpty(data.EngineVersion);
        Assert.Equal(["salary", "inss", "irrf"], data.Lines.Select(line => line.Kind));
        Assert.Equal(["inss", "irrf", "fgts"], data.Tables.Select(table => table.Tax));
        Assert.Contains(data.Steps, step => step.Tax == "inss" && step.Kind == "InssBand");
    }

    [Fact]
    public void UsaOSalarioDoMesInformadoELancaProventosEDescontos()
    {
        var content = Content(monthSalary: 3000m, entries:
        [
            new("Bônus", EntryType.Earning, 100m, true, true, true),
            new("Vale", EntryType.Deduction, 50m, false, false, false)
        ]);

        var data = Data(Evaluate(Subject(6000m), content));

        Assert.Equal((3000m, true), (data.Salary.Amount, data.MonthSalaryInformed));
        Assert.Equal(3100m, data.Totals.Earnings.Amount);
        Assert.Equal(
            data.Totals.Earnings.Amount - data.Totals.Deductions.Amount, data.Totals.Net.Amount);
        Assert.Equal(["salary", "earning", "deduction", "inss", "irrf"], data.Lines.Select(line => line.Kind));
    }

    [Fact]
    public void ImpedeSemCalcularEForaDaFolhaNaoCalcula()
    {
        var midMonth = Subject(3000m, new DateOnly(2026, 1, 12));
        var negative = Content(entries: [new("Adiantamento", EntryType.Deduction, 5000m, true, true, true)]);
        var off = MovementContent.Create(new(0, null, null, true, "Desligado", [])).Value;

        Assert.Equal("payroll.movement.month_salary_required", Evaluate(midMonth, Nothing).Impediment);
        Assert.Null(Evaluate(midMonth, Content(monthSalary: 1000m)).Impediment);
        Assert.Equal("payroll.inss_base_negative", Evaluate(Subject(3000m), negative).Impediment);
        Assert.Null(Evaluate(Subject(3000m), negative).Calculation);
        var skipped = Evaluate(midMonth, off);
        Assert.True(skipped.OffPayroll);
        Assert.Null(skipped.Impediment);
        Assert.Null(skipped.Calculation);
    }

    [Fact]
    public void ImpressaoDigitalSoMudaQuandoUmaEntradaDoCalculoMuda()
    {
        var baseline = Fingerprint(Subject(3000m), Nothing);
        var entry = new EntryData("Bônus", EntryType.Earning, 10m, true, true, true);
        var changedTables = new LegalTables(
            OfficialTables.All with { Fgts = [new FgtsTable(OfficialTables.Month(1990, 5), "Lei", 0.09m)] }, []);

        Assert.Equal(baseline, Fingerprint(Subject(3000.00m), Nothing));
        // O salário cadastrado não entra quando há salário do mês.
        Assert.Equal(
            Fingerprint(Subject(3000m), Content(monthSalary: 2000m)),
            Fingerprint(Subject(9000m), Content(monthSalary: 2000m, reason: "Outra justificativa")));
        string[] different =
        [
            baseline,
            Fingerprint(Subject(3000.01m), Nothing),
            Fingerprint(Subject(3000m, new DateOnly(2025, 3, 11)), Nothing),
            Fingerprint(Subject(3000m), MovementContent.Initial(1)),
            Fingerprint(Subject(3000m), Content(entries: [entry])),
            Fingerprint(Subject(3000m), Content(entries: [entry with { Description = "Prêmio" }])),
            Fingerprint(Subject(3000m), Content(entries: [entry with { Fgts = false }])),
            Fingerprint(Subject(3000m), Content(monthSalary: 3000m)),
            Fingerprint(Subject(3000m), Nothing, payment: 2),
            Fingerprint(Subject(3000m), Nothing, tables: changedTables)
        ];
        Assert.Equal(different.Length, different.Distinct().Count());
    }

    private static CalculationSubject Subject(decimal salary, DateOnly? admission = null) =>
        new(Guid.NewGuid(), Company, admission ?? new DateOnly(2025, 3, 10), new Money(salary), "12345678909");

    private static MovementContent Content(
        decimal? monthSalary = null, string? reason = null, params EntryData[] entries) =>
        MovementContent.Create(new(
            0, monthSalary, monthSalary is null ? null : reason ?? "Proporcional", false, null, entries)).Value;

    private static LineEvaluation Evaluate(
        CalculationSubject subject, MovementContent content, int payment = 1, LegalTables? tables = null) =>
        PayrollEvaluator.Evaluate(
            PayrollRun.Create(Office, Company, OfficialTables.Month(2026, 1), OfficialTables.Month(2026, payment)).Value,
            subject, content, tables ?? Tables, RoundingPolicy.Provisional);

    private static CalculationData Data(LineEvaluation line) => line.Calculation!;

    private static string Fingerprint(
        CalculationSubject subject, MovementContent content, int payment = 1, LegalTables? tables = null) =>
        Data(Evaluate(subject, content, payment, tables)).Fingerprint;
}
