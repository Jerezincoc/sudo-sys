using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

internal static class PayrollErrors
{
    public static Error SalaryNegative { get; } = new("payroll.salary_negative", "Salary cannot be negative.");

    public static Error InssOutOfRange { get; } =
        new("payroll.inss_out_of_range", "INSS must be between zero and the salary.");

    public static Error DependentsNegative { get; } =
        new("payroll.dependents_negative", "Dependents cannot be negative.");

    public static Error SalaryPrecision { get; } =
        new("payroll.salary_precision", "Salary cannot have more decimal places than the rounding policy.");
}
