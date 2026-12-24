using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

public sealed class PayslipPreviewBody
{
    public Guid EmployeeId { get; init; }

    public string? Competence { get; init; }

    public string? PaymentMonth { get; init; }

    public int? Dependents { get; init; }
}

public static class PayrollEndpoints
{
    public static void MapPayroll(this IEndpointRouteBuilder routes)
    {
        // Simulação: não grava nada. É POST para os dados não irem na URL (e nos logs).
        routes.MapPost("/payslips/preview", async (
                PayslipPreviewBody body, RegistryService registry, PayslipPreviewService payroll, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                // A API compõe os dois módulos; um não conhece o outro (OD-013).
                // Salário e cargo são os da competência pedida; a inválida é recusada adiante, pela folha.
                var competence = Competencia.Parse(body.Competence);
                var found = await registry.FindEmployeeAsync(
                    http.CompanyAccess(), body.EmployeeId, cancellationToken,
                    competence.IsSuccess ? competence.Value : null);
                if (found.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, found.Error);
                }

                var employee = found.Value.Employee;
                var preview = await payroll.PreviewAsync(
                    new PayslipPreviewRequest(
                        employee.AdmissionDate, new Money(employee.BaseSalary), body.Competence, body.PaymentMonth,
                        body.Dependents, employee.TerminationDate),
                    cancellationToken);
                return preview.IsFailure
                    ? Problems.Result(StatusOf(preview.Error), preview.Error)
                    : Results.Ok(Response(found.Value, preview.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollPayslipsView);
    }

    // Entrada malformada é 400; o resto é uma regra ou tabela que impede o cálculo.
    private static int StatusOf(Error error) =>
        error.Code == "competencia.invalid" || error == PayslipErrors.PaymentMonthInvalid
        || error == PayslipErrors.DependentsInvalid
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status422UnprocessableEntity;

    private static object Response(EmploymentDetails details, PayslipPreview preview)
    {
        var payslip = preview.Payslip;
        var deductions = payslip.Inss.Total + payslip.Irrf.Total;
        return new
        {
            competence = payslip.Competencia.ToString(),
            paymentMonth = payslip.PaymentMonth.ToString(),
            preview.Dependents,
            company = new { details.Company.LegalName, details.Company.Cnpj },
            employee = new
            {
                details.Employee.Name,
                details.Employee.Cpf,
                details.Employee.JobTitle,
                details.Employee.AdmissionDate
            },
            lines = new[]
            {
                new { code = "salary", type = "earning", amount = payslip.Gross.Amount },
                new { code = "inss", type = "deduction", amount = payslip.Inss.Total.Amount },
                new { code = "irrf", type = "deduction", amount = payslip.Irrf.Total.Amount }
            },
            totals = new
            {
                earnings = payslip.Gross.Amount,
                deductions = deductions.Amount,
                net = payslip.Net.Amount
            },
            fgts = new
            {
                @base = payslip.Gross.Amount,
                rate = payslip.Fgts.Steps[^1].Rate,
                amount = payslip.Fgts.Total.Amount
            },
            warnings = preview.Warnings.Select(warning => new
            {
                warning.Code,
                warning.Tax,
                tableEffectiveFrom = warning.TableEffectiveFrom?.ToString()
            }),
            memory = new[]
            {
                Memory("inss", payslip.Inss.Steps),
                Memory("irrf", payslip.Irrf.Steps),
                Memory("fgts", payslip.Fgts.Steps)
            },
            tables = preview.Tables.Select(table => new
            {
                table.Tax,
                effectiveFrom = table.EffectiveFrom.ToString(),
                table.Source,
                table.OfficiallyVerified
            })
        };
    }

    private static object Memory(string tax, IReadOnlyList<CalculationStep> steps) => new
    {
        tax,
        steps = steps.Select(step => new
        {
            kind = step.Kind.ToString(),
            @base = step.Base.Amount,
            rate = step.Rate,
            value = step.Value.Amount,
            step.Quantity
        })
    };
}
