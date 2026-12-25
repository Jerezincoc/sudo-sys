using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

public static class FormulaErrors
{
    public static Error DivisionByZero { get; } =
        new("payroll.formula.division_by_zero", "The formula divides by zero.");

    public static Error Overflow { get; } =
        new("payroll.formula.overflow", "The formula produces a number that is too large.");

    public static Error Unavailable(string variable) =>
        new("payroll.formula.variable_unavailable", $"{variable} is not available for this employee.");

    /// <summary><paramref name="position"/> começa em 1.</summary>
    internal static Error Syntax(string code, string detail, int position) =>
        new($"payroll.formula.{code}", $"{detail} (position {position}).");
}
