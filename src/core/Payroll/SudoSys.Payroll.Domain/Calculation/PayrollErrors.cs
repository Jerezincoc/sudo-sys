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

    public static Error EntryDescriptionRequired { get; } =
        new("payroll.entry_description_required", "Every entry needs a description.");

    public static Error EntryTypeInvalid { get; } =
        new("payroll.entry_type_invalid", "An entry is either an earning or a discount.");

    public static Error EntryAmountNotPositive { get; } =
        new("payroll.entry_amount_not_positive", "Entry amounts must be greater than zero.");

    public static Error EntryPrecision { get; } =
        new("payroll.entry_precision", "Entry amounts cannot have more decimal places than the rounding policy.");

    public static Error InssBaseNegative { get; } =
        new("payroll.inss_base_negative", "Discounts make the INSS base negative.");

    public static Error IrrfBaseNegative { get; } =
        new("payroll.irrf_base_negative", "Discounts make the IRRF taxable income negative.");

    public static Error FgtsBaseNegative { get; } =
        new("payroll.fgts_base_negative", "Discounts make the FGTS base negative.");
}
