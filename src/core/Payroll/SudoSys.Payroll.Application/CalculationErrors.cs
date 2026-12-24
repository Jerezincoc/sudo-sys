using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public static class CalculationErrors
{
    public static Error InProgress { get; } = new(
        "payroll.calculation.in_progress", "A calculation of this payroll run is already in progress.");

    public static Error KeyInvalid { get; } = new(
        "payroll.calculation.idempotency_key_invalid", "Send an idempotency key of up to 100 characters.");

    public static Error KeyReused { get; } = new(
        "payroll.calculation.idempotency_key_reused", "This idempotency key was used for another request.");

    public static Error NotFound { get; } = new("payroll.calculation.not_found", "Calculation not found.");

    public static Error Superseded { get; } = new(
        "payroll.calculation.superseded", "This calculation was replaced by a newer one; reload the payroll run.");

    public static Error Outdated { get; } = new(
        "payroll.calculation.outdated", "The data changed after this calculation; calculate again before checking.");

    public static Error SelectionEmpty { get; } = new(
        "payroll.calculation.selection_empty", "Choose at least one employee, or omit the list to calculate all.");
}
