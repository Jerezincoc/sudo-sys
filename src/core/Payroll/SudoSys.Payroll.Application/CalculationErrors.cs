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

    public static Error SelectionEmpty { get; } = new(
        "payroll.calculation.selection_empty", "Choose at least one employee, or omit the list to calculate all.");
}
