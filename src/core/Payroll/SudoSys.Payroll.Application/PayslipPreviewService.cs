using SudoSys.Payroll.Domain.Calculation;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

/// <summary>Competência e mês de pagamento em "MM/AAAA", como foram digitados.</summary>
public sealed record PayslipPreviewRequest(
    DateOnly AdmissionDate, Money Salary, string? Competence, string? PaymentMonth, int? Dependents,
    DateOnly? TerminationDate = null);

public sealed record UsedTable(string Tax, Competencia EffectiveFrom, string Source, bool OfficiallyVerified);

/// <summary>Pede conferência sem impedir o cálculo: a decisão é do profissional.</summary>
public sealed record PayslipWarning(string Code, string? Tax = null, Competencia? TableEffectiveFrom = null);

public sealed record PayslipPreview(
    Payslip Payslip, int Dependents, IReadOnlyList<UsedTable> Tables, IReadOnlyList<PayslipWarning> Warnings);

/// <summary>Simulação de um salário mensal: calcula e devolve, sem gravar nada.</summary>
public sealed class PayslipPreviewService(ILegalTableStore store)
{
    public const int MaxDependents = 99;

    public async Task<Result<PayslipPreview>> PreviewAsync(
        PayslipPreviewRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var competence = Competencia.Parse(request.Competence);
        if (competence.IsFailure)
        {
            return Result.Failure<PayslipPreview>(competence.Error);
        }

        var paymentMonth = Competencia.Parse(request.PaymentMonth);
        if (paymentMonth.IsFailure)
        {
            return Result.Failure<PayslipPreview>(PayslipErrors.PaymentMonthInvalid);
        }

        if (request.Dependents is not (>= 0 and <= MaxDependents))
        {
            return Result.Failure<PayslipPreview>(PayslipErrors.DependentsInvalid);
        }

        var admission = Competencia.Create(request.AdmissionDate.Year, request.AdmissionDate.Month).Value;
        if (competence.Value < admission)
        {
            return Result.Failure<PayslipPreview>(PayslipErrors.CompetenceBeforeAdmission);
        }

        // Sem regra de proporcionalidade definida, o mês incompleto não é calculado.
        if (competence.Value == admission && request.AdmissionDate.Day > 1)
        {
            return Result.Failure<PayslipPreview>(PayslipErrors.ProrationNotImplemented);
        }

        if (request.TerminationDate is { } termination)
        {
            var exit = Competencia.Create(termination.Year, termination.Month).Value;
            if (competence.Value > exit)
            {
                return Result.Failure<PayslipPreview>(PayslipErrors.CompetenceAfterTermination);
            }

            if (competence.Value == exit && termination.Day < DateTime.DaysInMonth(termination.Year, termination.Month))
            {
                return Result.Failure<PayslipPreview>(PayslipErrors.TerminationProrationNotImplemented);
            }
        }

        var legal = await store.LoadAsync(cancellationToken);
        var dependents = request.Dependents.Value;
        var calculated = PayslipCalculator.Calculate(
            competence.Value, paymentMonth.Value, request.Salary, dependents, legal.Tables,
            RoundingPolicy.Provisional);
        if (calculated.IsFailure)
        {
            return Result.Failure<PayslipPreview>(calculated.Error);
        }

        var payslip = calculated.Value;
        UsedTable Used(string tax, TaxResult result) => new(
            tax, result.TableEffectiveFrom, result.TableSource,
            legal.Verified.Contains((tax, result.TableEffectiveFrom)));
        return Result.Success(new PayslipPreview(
            payslip, dependents,
            [Used("inss", payslip.Inss), Used("irrf", payslip.Irrf.Tax), Used("fgts", payslip.Fgts)],
            Warnings(payslip)));
    }

    // As tabelas não têm fim de vigência: a de um ano anterior pode já ter sido substituída sem
    // ninguém cadastrar a nova. O FGTS fica de fora, porque a alíquota não é reajustada por ano.
    private static List<PayslipWarning> Warnings(Payslip payslip)
    {
        var warnings = new List<PayslipWarning>();
        void CheckYear(string tax, TaxResult result, Competencia reference)
        {
            if (result.TableEffectiveFrom.Year < reference.Year)
            {
                warnings.Add(new("payroll.table_from_previous_year", tax, result.TableEffectiveFrom));
            }
        }

        CheckYear("inss", payslip.Inss, payslip.Competencia);
        CheckYear("irrf", payslip.Irrf.Tax, payslip.PaymentMonth);
        // Pode ser adiantamento: avisa, não recusa.
        if (payslip.PaymentMonth < payslip.Competencia)
        {
            warnings.Add(new("payroll.payment_before_competence"));
        }

        return warnings;
    }
}
