using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public static class RunErrors
{
    public static Error NoPreviousCompetence { get; } = new(
        "payroll.run.no_previous_competence", "There is no competence before this one.");

    public static Error CompanyNotFound { get; } = new("company.not_found", "Company not found.");

    public static Error RunNotFound { get; } = new("payroll.run.not_found", "Payroll run not found.");

    public static Error RunExists { get; } =
        new("payroll.run.already_exists", "This company already has a payroll run for this competence.");

    public static Error PaymentMonthWithoutTable { get; } =
        new("payroll.irrf_table_not_found", "No irrf table is effective for the payment month.");

    public static Error EmploymentNotInRun { get; } = new(
        "payroll.employment_not_in_run", "This employee does not belong to this payroll run.");

    public static Error EmploymentTerminated { get; } = new(
        PayrollEvaluator.EmploymentTerminated, "The employment ended by the end of this competence.");

    public static Error VersionConflict { get; } = new(
        "payroll.movement.version_conflict", "The movement was changed by another operation; reload and try again.");

    public static Error InvalidPage { get; } =
        new("payroll.page.invalid", "Page must be at least 1 and page size between 1 and 200.");
}
