using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class PayrollRunTests
{
    private static readonly OfficeId Office = OfficeId.New();
    private static readonly CompanyId Company = CompanyId.New();

    [Fact]
    public void NasceMensalEAberta()
    {
        var run = PayrollRun.Create(Office, Company, Month(2026, 2), Month(2026, 3)).Value;

        Assert.Equal(RunKind.Monthly, run.Kind);
        Assert.Equal(RunState.Open, run.State);
        Assert.Equal(new DateOnly(2026, 2, 28), run.LastDayOfCompetence);
        Assert.True(run.EnsureAcceptsMovement().IsSuccess);
    }

    [Fact]
    public void ExigeEscritorioEEmpresa()
    {
        Assert.True(PayrollRun.Create(default, Company, Month(2026, 2), Month(2026, 3)).IsFailure);
        Assert.True(PayrollRun.Create(Office, default, Month(2026, 2), Month(2026, 3)).IsFailure);
    }

    private static Competencia Month(int year, int month) => Competencia.Create(year, month).Value;
}
