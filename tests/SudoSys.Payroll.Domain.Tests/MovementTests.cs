using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class MovementTests
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Author = Guid.NewGuid();

    private static readonly EntryData Bonus = new("Bônus", EntryType.Earning, 150.25m, true, true, false);

    [Fact]
    public void TiraCaracteresDeControleDoTexto()
    {
        var content = Content(new MovementData(
            0, null, null, false, null, [Bonus with { Description = "Hora\u0000 extra\n" }])).Value;

        Assert.Equal("Hora extra", Assert.Single(content.Entries).Description);
    }

    [Fact]
    public void AceitaConteudoCompleto()
    {
        var content = Content(new MovementData(2, 1000m, " Admitido no dia 10 ", false, null, [Bonus])).Value;

        Assert.Equal(2, content.Dependents);
        Assert.Equal(new Money(1000m), content.MonthSalary);
        Assert.Equal("Admitido no dia 10", content.MonthSalaryReason);
        var entry = Assert.Single(content.Entries);
        Assert.Equal((EntryType.Earning, new Money(150.25m), true, true, false),
            (entry.Type, entry.Amount, entry.Inss, entry.Irrf, entry.Fgts));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(100)]
    public void RecusaDependentesForaDoIntervalo(int? dependents) =>
        Refused(Data() with { Dependents = dependents }, "payroll.movement.dependents_invalid");

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10.001")]
    [InlineData("1000000000")]
    public void RecusaSalarioDoMesInvalido(string salary) =>
        Refused(
            Data() with { MonthSalary = decimal.Parse(salary, System.Globalization.CultureInfo.InvariantCulture), MonthSalaryReason = "x" },
            "payroll.movement.month_salary_invalid");

    [Fact]
    public void SalarioDoMesPedeJustificativaEVice()
    {
        Refused(Data() with { MonthSalary = 10m, MonthSalaryReason = " " }, "payroll.movement.month_salary_reason_invalid");
        Refused(Data() with { MonthSalaryReason = "sem salário" }, "payroll.movement.month_salary_reason_unexpected");
    }

    [Fact]
    public void ForaDaFolhaPedeMotivoEVice()
    {
        Refused(Data() with { OffPayroll = null }, "payroll.movement.off_payroll_required");
        Refused(Data() with { OffPayroll = true }, "payroll.movement.off_payroll_reason_invalid");
        Refused(Data() with { OffPayrollReason = "desligado" }, "payroll.movement.off_payroll_reason_unexpected");
        Assert.True(Content(Data() with { OffPayroll = true, OffPayrollReason = "desligado" }).IsSuccess);
    }

    [Fact]
    public void ExigeAListaDeLancamentosELimitaOTamanho()
    {
        Refused(Data() with { Entries = null }, "payroll.movement.entries_required");
        Refused(Data() with { Entries = [.. Enumerable.Repeat(Bonus, 101)] }, "payroll.movement.too_many_entries");
    }

    [Fact]
    public void RecusaLancamentoIncompletoOuNegativo()
    {
        void Entry(EntryData entry, string code) => Refused(Data() with { Entries = [entry] }, code);

        Entry(Bonus with { Description = " " }, "payroll.movement.entry.description_invalid");
        Entry(Bonus with { Type = null }, "payroll.movement.entry.type_invalid");
        Entry(Bonus with { Amount = 0m }, "payroll.movement.entry.amount_invalid");
        Entry(Bonus with { Amount = -5m }, "payroll.movement.entry.amount_invalid");
        Entry(Bonus with { Amount = 1.005m }, "payroll.movement.entry.amount_invalid");
        Entry(Bonus with { Inss = null }, "payroll.movement.entry.incidences_required");
        Entry(Bonus with { Irrf = null }, "payroll.movement.entry.incidences_required");
        Entry(Bonus with { Fgts = null }, "payroll.movement.entry.incidences_required");
    }

    [Fact]
    public void CriarRegistraAlteracaoSemAntesComAutorEHoraEmUtc()
    {
        var run = Run();
        var employment = Guid.NewGuid();

        var (movement, change) = Movement.Create(
            run, employment, Content(Data()).Value, Author, new DateTimeOffset(2026, 2, 10, 9, 0, 0, TimeSpan.FromHours(-3)));

        Assert.Equal((run.OfficeId, run.Id, employment), (movement.OfficeId, movement.RunId, movement.EmploymentId));
        Assert.Null(change.Before);
        Assert.Equal(movement.Content, change.After);
        Assert.Equal((Author, Now), (change.AuthorId, change.ChangedAtUtc));
        Assert.Equal(TimeSpan.Zero, change.ChangedAtUtc.Offset);
    }

    [Fact]
    public void AlterarGuardaAntesEDepois()
    {
        var (movement, _) = Movement.Create(Run(), Guid.NewGuid(), Content(Data()).Value, Author, Now);

        var change = movement.Change(Content(Data() with { Entries = [Bonus] }).Value, Author, Now.AddHours(1));

        Assert.NotNull(change);
        Assert.Empty(change.Before!.Entries);
        Assert.Single(change.After.Entries);
        Assert.Single(movement.Entries);
        Assert.Equal(Now.AddHours(1), movement.UpdatedAtUtc);
    }

    [Fact]
    public void GravarOMesmoConteudoNaoGeraAlteracao()
    {
        var (movement, _) = Movement.Create(
            Run(), Guid.NewGuid(), Content(Data() with { Entries = [Bonus] }).Value, Author, Now);

        Assert.Null(movement.Change(Content(Data() with { Entries = [Bonus] }).Value, Author, Now.AddHours(1)));
        Assert.Equal(Now, movement.UpdatedAtUtc);
    }

    private static MovementData Data() => new(0, null, null, false, null, []);

    private static Result<MovementContent> Content(MovementData data) => MovementContent.Create(data);

    private static void Refused(MovementData data, string code) => Assert.Equal(code, Content(data).Error.Code);

    private static PayrollRun Run() => PayrollRun.Create(
        OfficeId.New(), CompanyId.New(), Competencia.Create(2026, 2).Value, Competencia.Create(2026, 3).Value).Value;
}
