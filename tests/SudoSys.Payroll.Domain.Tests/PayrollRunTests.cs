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
    }

    [Fact]
    public void PassaPorCalculandoAteCalculadaERecalcula()
    {
        var run = Run();

        Assert.True(run.BeginCalculation().IsSuccess);
        Assert.Equal(RunState.Calculating, run.State);
        Assert.True(run.CompleteCalculation().IsSuccess);
        Assert.Equal(RunState.Calculated, run.State);
        Assert.True(run.BeginCalculation().IsSuccess);
        Assert.Equal(RunState.Calculating, run.State);
    }

    [Theory]
    [InlineData(RunState.Open)]
    [InlineData(RunState.Calculated)]
    public void FalhaVoltaAoEstadoAnterior(RunState previous)
    {
        var run = Run();
        run.BeginCalculation();

        Assert.True(run.AbortCalculation(previous).IsSuccess);
        Assert.Equal(previous, run.State);
    }

    [Fact]
    public void RecusaTransicaoForaDaMaquinaDeEstados()
    {
        var run = Run();

        Assert.Equal("payroll.run.transition_invalid", run.CompleteCalculation().Error.Code);
        Assert.True(run.AbortCalculation(RunState.Open).IsFailure);
        run.BeginCalculation();
        Assert.True(run.BeginCalculation().IsFailure);
        Assert.True(run.AbortCalculation(RunState.Calculating).IsFailure);
    }

    private static PayrollRun Run() => PayrollRun.Create(Office, Company, Month(2026, 2), Month(2026, 3)).Value;

    [Fact]
    public void ExigeEscritorioEEmpresa()
    {
        Assert.True(PayrollRun.Create(default, Company, Month(2026, 2), Month(2026, 3)).IsFailure);
        Assert.True(PayrollRun.Create(Office, default, Month(2026, 2), Month(2026, 3)).IsFailure);
    }

    private static Competencia Month(int year, int month) => Competencia.Create(year, month).Value;
}
