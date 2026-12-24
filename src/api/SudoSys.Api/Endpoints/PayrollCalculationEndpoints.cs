using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Payroll.Application;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

/// <summary>Memória e conferência de um resultado. A API compõe Cadastro e Folha (OD-013).</summary>
public static class PayrollCalculationEndpoints
{
    public static void MapPayrollCalculations(this IEndpointRouteBuilder routes)
    {
        var calculations = routes.MapGroup("/payroll/calculations");

        calculations.MapGet("/{id:guid}", async (
                Guid id, RegistryService registry, PayrollCalculationService payroll, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var (found, employee, problem) = await LoadAsync(id, registry, payroll, http, cancellationToken);
                if (problem is not null)
                {
                    return problem;
                }

                var status = await payroll.StatusAsync(
                    found!, PayrollRunEndpoints.Subject(employee!), cancellationToken);
                return Results.Ok(Memory(found!, employee!, status));
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        calculations.MapPut("/{id:guid}/check", (
                Guid id, RegistryService registry, PayrollCalculationService payroll, HttpContext http,
                CancellationToken cancellationToken) => CheckAsync(
                id, check: true, registry, payroll, http, cancellationToken))
            .RequirePermission(PermissionCatalog.PayrollRunsCheck);

        calculations.MapDelete("/{id:guid}/check", (
                Guid id, RegistryService registry, PayrollCalculationService payroll, HttpContext http,
                CancellationToken cancellationToken) => CheckAsync(
                id, check: false, registry, payroll, http, cancellationToken))
            .RequirePermission(PermissionCatalog.PayrollRunsCheck);
    }

    private static async Task<IResult> CheckAsync(
        Guid id, bool check, RegistryService registry, PayrollCalculationService payroll, HttpContext http,
        CancellationToken cancellationToken)
    {
        var (found, employee, problem) = await LoadAsync(id, registry, payroll, http, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var saved = await payroll.SetCheckAsync(
            found!, PayrollRunEndpoints.Subject(employee!), check, http.UserId(), cancellationToken);
        return saved.IsFailure
            ? Problems.Result(StatusCodes.Status409Conflict, saved.Error)
            : Results.Ok(new { calculationId = id, @checked = check });
    }

    private static async Task<(FoundCalculation? Found, EmployeeView? Employee, IResult? Problem)> LoadAsync(
        Guid id, RegistryService registry, PayrollCalculationService payroll, HttpContext http,
        CancellationToken cancellationToken)
    {
        var found = await payroll.FindAsync(new RunScope(http.CompanyAccess().Only), id, cancellationToken);
        if (found.IsFailure)
        {
            return (null, null, Problems.Result(StatusCodes.Status404NotFound, found.Error));
        }

        var employee = await registry.FindEmployeeAsync(
            http.CompanyAccess(), found.Value.Calculation.EmploymentId, cancellationToken,
            Competencia.Parse(found.Value.Run.Competence).Value);
        return employee.IsFailure
            ? (null, null, Problems.Result(StatusCodes.Status404NotFound, employee.Error))
            : (found.Value, employee.Value.Employee, null);
    }

    private static object Memory(FoundCalculation found, EmployeeView employee, CalculationStatus status)
    {
        var (run, calculation) = found;
        var data = calculation.Data;
        // Marca de resultado que deixou de valer não aparece como conferido.
        var mark = status == CalculationStatus.Current && calculation.Check is { Checked: true }
            ? calculation.Check
            : null;
        return new
        {
            calculation.Id,
            calculation.RunId,
            calculation.EmploymentId,
            status = status switch
            {
                CalculationStatus.Current => "current",
                CalculationStatus.Outdated => "outdated",
                CalculationStatus.Superseded => "superseded",
                _ => throw new InvalidOperationException("Unknown status.")
            },
            @checked = mark is not null,
            checkedBy = mark?.AuthorId,
            checkedAt = mark?.AtUtc,
            run.Competence,
            paymentMonth = data.PaymentMonth.ToString(),
            calculation.CreatedBy,
            createdAt = calculation.CreatedAtUtc,
            replacedAt = calculation.ReplacedAtUtc,
            employment = new { employee.Name, employee.Cpf },
            inputs = new
            {
                salary = data.Salary.Amount,
                data.MonthSalaryInformed,
                data.Dependents,
                data.AdmissionDate
            },
            data.EngineVersion,
            rounding = new { decimals = data.RoundingDecimals, mode = data.RoundingMode.ToString() },
            data.UsedSimplifiedDiscount,
            totals = PayrollRunEndpoints.Totals(data.Totals),
            bases = Bases(data),
            lines = Lines(data),
            memory = Steps(data),
            tables = data.Tables.Select(table => new
            {
                table.Tax,
                effectiveFrom = table.EffectiveFrom.ToString(),
                table.Source
            })
        };
    }

    internal static object Bases(CalculationData data) =>
        new { inss = data.InssBase.Amount, irrf = data.IrrfBase.Amount, fgts = data.FgtsBase.Amount };

    internal static IEnumerable<object> Lines(CalculationData data) => data.Lines.Select(line => new
    {
        line.Kind,
        line.Description,
        amount = line.Amount.Amount,
        line.Inss,
        line.Irrf,
        line.Fgts
    });

    internal static IEnumerable<object> Steps(CalculationData data) =>
        data.Steps.GroupBy(step => step.Tax).Select(tax => new
        {
            tax = tax.Key,
            steps = tax.Select(step => new { step.Kind, step.Base, step.Rate, step.Value, step.Quantity })
        });
}
