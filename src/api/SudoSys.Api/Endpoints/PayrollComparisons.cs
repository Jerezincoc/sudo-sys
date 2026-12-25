using SudoSys.Payroll.Application;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

/// <summary>Monta a leitura da comparação com a folha anterior.</summary>
internal static class PayrollComparisons
{
    public static object Response(RunView run, IReadOnlyList<EmployeeView> employees, RunComparison comparison)
    {
        var people = employees.ToDictionary(employee => employee.Id);
        return new
        {
            runId = run.Id,
            run.Competence,
            comparison.LeftOut,
            previous = new
            {
                competence = comparison.PreviousCompetence,
                runId = comparison.PreviousRunId,
                status = comparison.PreviousStatus switch
                {
                    PreviousStatus.Missing => "missing",
                    PreviousStatus.NotCalculated => "not_calculated",
                    PreviousStatus.Available => "available",
                    _ => throw new InvalidOperationException("Unknown status.")
                }
            },
            items = comparison.Lines.Select(line =>
            {
                var employee = people[line.EmploymentId];
                return new
                {
                    employment = new { employee.Id, employee.Name, employee.Cpf },
                    membership = line.Membership switch
                    {
                        Membership.Stayed => "stayed",
                        Membership.Entered => "entered",
                        Membership.Left => "left",
                        _ => throw new InvalidOperationException("Unknown membership.")
                    },
                    line.Changed,
                    current = Side(line.Current),
                    previous = Side(line.Previous),
                    salaryDifference = Difference(line.Salary),
                    netDifference = Difference(line.Net),
                    line.DependentsChanged,
                    entries = line.Entries.Select(entry => new
                    {
                        entry.Type,
                        entry.Description,
                        before = entry.Before?.Amount,
                        after = entry.After?.Amount,
                        entry.IncidencesChanged
                    })
                };
            })
        };
    }

    private static object Side(ComparisonSide side) => new
    {
        state = side.State switch
        {
            SideState.Current => "current",
            SideState.Outdated => "outdated",
            SideState.NotCalculated => "not_calculated",
            SideState.Blocked => "blocked",
            SideState.OffPayroll => "off_payroll",
            SideState.Terminated => "terminated",
            SideState.Absent => "absent",
            _ => throw new InvalidOperationException("Unknown state.")
        },
        salary = side.Salary?.Amount,
        side.MonthSalaryInformed,
        side.Dependents,
        net = side.Net?.Amount
    };

    private static object? Difference(ComparisonDifference? difference) =>
        difference is null ? null : new { amount = difference.Amount.Amount, difference.Percent };
}
