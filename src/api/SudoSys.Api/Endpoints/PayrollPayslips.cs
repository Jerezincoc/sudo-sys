using SudoSys.Payroll.Application;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

/// <summary>Monta a leitura dos holerites da folha a partir dos resultados gravados (OD-020).</summary>
internal static class PayrollPayslips
{
    public static object Response(
        RunView run, CompanyView company, IReadOnlyList<EmployeeView> employees,
        IReadOnlyList<MovementLine> lines, SheetResults results)
    {
        var (sheet, calculations, verified) = results;
        // Só o resultado atual pode ser impresso, então só ele entra nos totais do resumo.
        var printable = sheet.Lines.Values
            .Where(line => line.Situation == LineSituation.Current).Select(line => line.Totals!).ToList();
        Money Sum(Func<CalculationTotals, Money> value) =>
            printable.Aggregate(Money.Zero, (sum, totals) => sum + value(totals));
        return new
        {
            runId = run.Id,
            run.Competence,
            run.PaymentMonth,
            warnings = PayrollRunEndpoints.Coded(run.Warnings),
            company = new { company.LegalName, company.Cnpj },
            totals = PayrollRunEndpoints.Totals(new CalculationTotals(
                Sum(totals => totals.Earnings), Sum(totals => totals.Deductions), Sum(totals => totals.Inss),
                Sum(totals => totals.Irrf), Sum(totals => totals.Net), Sum(totals => totals.Fgts))),
            items = employees.Zip(lines, (employee, line) =>
            {
                var status = sheet.Lines[employee.Id];
                var stored = status.Situation is LineSituation.Current or LineSituation.Outdated
                    ? calculations[status.CalculationId!.Value]
                    : null;
                return new
                {
                    employment = new
                    {
                        employee.Id,
                        employee.Name,
                        employee.Cpf,
                        employee.JobTitle,
                        employee.AdmissionDate
                    },
                    situation = PayrollRunEndpoints.SituationName(status.Situation),
                    status.OffPayroll,
                    @checked = status.Checked,
                    warnings = PayrollRunEndpoints.Coded([.. line.Warnings.Union(status.Warnings)]),
                    impediments = PayrollRunEndpoints.Coded(
                        [.. line.Impediments.Union(status.Impediment is { } code ? [code] : [])]),
                    payslip = stored is null ? null : Payslip(stored, verified)
                };
            })
        };
    }

    private static object Payslip(
        CalculationDetail calculation, IReadOnlyCollection<(string Tax, Competencia EffectiveFrom)> verified)
    {
        var data = calculation.Data;
        return new
        {
            calculationId = calculation.Id,
            calculatedAt = calculation.CreatedAtUtc,
            paymentMonth = data.PaymentMonth.ToString(),
            salary = data.Salary.Amount,
            data.MonthSalaryInformed,
            data.Dependents,
            data.AdmissionDate,
            totals = PayrollRunEndpoints.Totals(data.Totals),
            bases = PayrollCalculationEndpoints.Bases(data),
            fgtsRate = data.Steps.LastOrDefault(step => step.Tax == "fgts" && step.Rate is not null)?.Rate,
            lines = PayrollCalculationEndpoints.Lines(data),
            memory = PayrollCalculationEndpoints.Steps(data),
            tables = data.Tables.Select(table => new
            {
                table.Tax,
                effectiveFrom = table.EffectiveFrom.ToString(),
                table.Source,
                officiallyVerified = verified.Contains((table.Tax, table.EffectiveFrom))
            })
        };
    }
}
