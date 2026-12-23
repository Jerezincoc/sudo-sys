using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public static class PayslipErrors
{
    public static Error PaymentMonthInvalid { get; } =
        new("payroll.payment_month_invalid", "Payment month must be a valid month in the MM/AAAA format.");

    public static Error DependentsInvalid { get; } =
        new("payroll.dependents_invalid", "Dependents must be between 0 and 99.");

    public static Error CompetenceBeforeAdmission { get; } =
        new("payroll.competence_before_admission", "Competence is before the admission month.");

    public static Error ProrationNotImplemented { get; } =
        new("payroll.admission_proration_not_implemented", "Proporcional ainda não implementado.");
}
