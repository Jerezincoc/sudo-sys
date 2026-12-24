using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Runs;

public enum RunKind
{
    Monthly
}

/// <summary>Estado da folha (OD-021): Aberta → Calculando → Calculada → Calculando.</summary>
public enum RunState
{
    Open,
    Calculating,
    Calculated
}

/// <summary>Folha de uma empresa numa competência: o escopo exclusivo do cálculo (OD-002).</summary>
public sealed class PayrollRun
{
    private PayrollRun()
    {
        Competence = null!;
        PaymentMonth = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public CompanyId CompanyId { get; private init; }

    public Competencia Competence { get; private init; }

    public RunKind Kind { get; private init; }

    public Competencia PaymentMonth { get; private init; }

    public RunState State { get; private set; }

    public DateOnly FirstDayOfCompetence => new(Competence.Year, Competence.Month, 1);

    public DateOnly LastDayOfCompetence =>
        new(Competence.Year, Competence.Month, DateTime.DaysInMonth(Competence.Year, Competence.Month));

    public static Result<PayrollRun> Create(
        OfficeId officeId, CompanyId companyId, Competencia competence, Competencia paymentMonth)
    {
        ArgumentNullException.ThrowIfNull(competence);
        ArgumentNullException.ThrowIfNull(paymentMonth);
        if (officeId.Value == Guid.Empty || companyId.Value == Guid.Empty)
        {
            return Result.Failure<PayrollRun>(
                new Error("payroll.run.owner_invalid", "A payroll run requires an office and a company."));
        }

        return Result.Success(new PayrollRun
        {
            Id = Guid.CreateVersion7(),
            OfficeId = officeId,
            CompanyId = companyId,
            Competence = competence,
            Kind = RunKind.Monthly,
            PaymentMonth = paymentMonth,
            State = RunState.Open
        });
    }

    public Result BeginCalculation() =>
        Move(State is RunState.Open or RunState.Calculated, RunState.Calculating);

    public Result CompleteCalculation() => Move(State == RunState.Calculating, RunState.Calculated);

    /// <summary>A falha ou a interrupção volta ao estado anterior ao cálculo.</summary>
    public Result AbortCalculation(RunState previous) =>
        Move(State == RunState.Calculating && previous != RunState.Calculating, previous);

    private Result Move(bool allowed, RunState to)
    {
        if (!allowed)
        {
            return Result.Failure(new Error(
                "payroll.run.transition_invalid", "The payroll run cannot move to this state now."));
        }

        State = to;
        return Result.Success();
    }
}
