using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Runs;

public enum RunKind
{
    Monthly
}

/// <summary>Estado da folha (OD-021). Calculando e Calculada chegam junto com o cálculo.</summary>
public enum RunState
{
    Open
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

    public RunState State { get; private init; }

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

    /// <summary>O movimento só muda com a folha aberta.</summary>
    public Result EnsureAcceptsMovement() => State == RunState.Open
        ? Result.Success()
        : Result.Failure(new Error("payroll.run.not_open", "This payroll run is not open for changes."));
}
