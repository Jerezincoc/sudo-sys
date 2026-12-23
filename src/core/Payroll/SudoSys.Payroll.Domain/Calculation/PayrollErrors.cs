using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

internal static class PayrollErrors
{
    public static Error SalaryNegative { get; } = new("payroll.salary_negative", "Salary cannot be negative.");
}
