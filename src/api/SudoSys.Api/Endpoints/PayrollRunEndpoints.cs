using SudoSys.Api.Security;
using SudoSys.Identity.Domain;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

public sealed class PayrollRunBody
{
    public Guid CompanyId { get; init; }

    public string? Competence { get; init; }

    public string? PaymentMonth { get; init; }
}

public sealed class MovementEntryBody
{
    public string? Description { get; init; }

    /// <summary><c>earning</c> ou <c>deduction</c>.</summary>
    public string? Type { get; init; }

    public decimal Amount { get; init; }

    public bool? Inss { get; init; }

    public bool? Irrf { get; init; }

    public bool? Fgts { get; init; }

    internal EntryData Data() => new(
        Description,
        Type switch { "earning" => EntryType.Earning, "deduction" => EntryType.Deduction, _ => null },
        Amount, Inss, Irrf, Fgts);
}

public sealed class MovementBody
{
    public int? Dependents { get; init; }

    public decimal? MonthSalary { get; init; }

    public string? MonthSalaryReason { get; init; }

    public bool? OffPayroll { get; init; }

    public string? OffPayrollReason { get; init; }

    public List<MovementEntryBody?>? Entries { get; init; }

    /// <summary>A versão lida; nula na primeira gravação.</summary>
    public string? Version { get; init; }

    internal MovementData Data() => new(
        Dependents, MonthSalary, MonthSalaryReason, OffPayroll, OffPayrollReason,
        Entries?.Select(entry => (entry ?? new MovementEntryBody()).Data()).ToList());
}

public sealed class CopyEntriesBody
{
    public List<CopySelectionBody?>? Items { get; init; }
}

public sealed class CopySelectionBody
{
    public Guid EmploymentId { get; init; }

    /// <summary>A versão do movimento de origem mostrada na prévia.</summary>
    public string? SourceVersion { get; init; }
}

public sealed class CalculateBody
{
    /// <summary>Gerada pela tela, uma por intenção de calcular; repetida, não calcula de novo.</summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>Nulo calcula todos os vínculos da folha.</summary>
    public List<Guid>? EmploymentIds { get; init; }
}

/// <summary>A API compõe Cadastro e Folha; um módulo não conhece o outro (OD-013).</summary>
public static class PayrollRunEndpoints
{
    public static void MapPayrollRuns(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/companies/{id:guid}/movement-history", async (
                Guid id, RegistryService registry, PayrollRunService payroll, HttpContext http,
                CancellationToken cancellationToken, int page = 1, int pageSize = 50) =>
            {
                var company = await registry.GetCompanyAsync(http.CompanyAccess(), id, cancellationToken);
                return company.IsFailure
                    ? Problems.Result(StatusCodes.Status404NotFound, company.Error)
                    : Changes(await payroll.HistoryAsync(
                        Scope(http), CompanyId.From(id).Value, null, page, pageSize, cancellationToken));
            })
            .RequirePermission(PermissionCatalog.PayrollHistoryView)
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        routes.MapGet("/employees/{id:guid}/movement-history", async (
                Guid id, RegistryService registry, PayrollRunService payroll, HttpContext http,
                CancellationToken cancellationToken, int page = 1, int pageSize = 50) =>
            {
                var employee = await registry.FindEmployeeAsync(http.CompanyAccess(), id, cancellationToken);
                return employee.IsFailure
                    ? Problems.Result(StatusCodes.Status404NotFound, employee.Error)
                    : Changes(await payroll.HistoryAsync(Scope(http), null, id, page, pageSize, cancellationToken));
            })
            .RequirePermission(PermissionCatalog.PayrollHistoryView)
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        var runs = routes.MapGroup("/payroll/runs");

        runs.MapPost("", async (
                PayrollRunBody body, RegistryService registry, PayrollRunService payroll, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var company = await registry.GetCompanyAsync(http.CompanyAccess(), body.CompanyId, cancellationToken);
                if (company.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, company.Error);
                }

                var run = await payroll.CreateAsync(
                    Scope(http), CompanyId.From(company.Value.Id).Value, body.Competence, body.PaymentMonth,
                    cancellationToken);
                return run.IsFailure
                    ? Failure(run.Error)
                    : Results.Created($"/payroll/runs/{run.Value.Id}", Summary(run.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollRunsEdit);

        runs.MapGet("", async (
                RegistryService registry, PayrollRunService payroll, HttpContext http,
                CancellationToken cancellationToken, Guid companyId, int page = 1, int pageSize = 50) =>
            {
                // Empresa inexistente não é o mesmo que empresa sem folhas.
                var company = await registry.GetCompanyAsync(http.CompanyAccess(), companyId, cancellationToken);
                if (company.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, company.Error);
                }

                var list = await payroll.ListAsync(Scope(http), companyId, page, pageSize, cancellationToken);
                if (list.IsFailure)
                {
                    return Failure(list.Error);
                }

                var (items, total, number, size) = list.Value;
                return Results.Ok(new { items = items.Select(Summary), total, page = number, pageSize = size });
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        runs.MapGet("/{id:guid}", async (
                Guid id, RegistryService registry, PayrollRunService payroll, PayrollCalculationService calculation,
                HttpContext http, CancellationToken cancellationToken, int page = 1, int pageSize = 50) =>
            {
                var found = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (found.IsFailure)
                {
                    return Failure(found.Error);
                }

                var run = found.Value;
                var access = http.CompanyAccess();
                var company = await registry.GetCompanyAsync(access, run.CompanyId, cancellationToken);
                if (company.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, company.Error);
                }

                if (page < 1 || pageSize is < 1 or > PayrollRunService.MaxPageSize
                    || page > int.MaxValue / PayrollRunService.MaxPageSize)
                {
                    return Problems.Result(StatusCodes.Status400BadRequest, RegistryErrors.InvalidPage);
                }

                // Uma leitura só: a página é um recorte dela, e os totais, da folha inteira.
                var everyone = await AllEmployeesAsync(registry, http, run, cancellationToken);
                if (everyone.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, everyone.Error);
                }

                var members = await payroll.MembersAsync(
                    run.Id, [.. everyone.Value.Select(Facts)], cancellationToken);
                List<EmployeeView> included = [.. everyone.Value.Where(employee => members.Contains(employee.Id))];
                List<EmployeeView> shown = [.. included.Skip((page - 1) * pageSize).Take(pageSize)];
                var lines = await payroll.LinesAsync(run, [.. shown.Select(Facts)], cancellationToken);
                var sheet = await calculation.SheetAsync(
                    run.Id, [.. included.Select(Subject)], cancellationToken);
                return Results.Ok(new
                {
                    run.Id,
                    run.CompanyId,
                    run.Competence,
                    run.Kind,
                    run.PaymentMonth,
                    run.State,
                    warnings = Coded(run.Warnings),
                    company = new { company.Value.LegalName, company.Value.Cnpj },
                    totals = Totals(sheet.Totals),
                    counts = sheet.Counts,
                    items = shown.Zip(lines, (employee, line) =>
                        SheetRow(employee, line, sheet.Lines[employee.Id])),
                    total = included.Count,
                    page,
                    pageSize
                });
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        // Leitura para imprimir holerites e resumo: só o que está gravado, nada é recalculado nem alterado.
        runs.MapGet("/{id:guid}/payslips", async (
                Guid id, RegistryService registry, PayrollRunService payroll, PayrollCalculationService calculation,
                HttpContext http, CancellationToken cancellationToken, Guid? employmentId = null) =>
            {
                var found = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (found.IsFailure)
                {
                    return Failure(found.Error);
                }

                var run = found.Value;
                var company = await registry.GetCompanyAsync(http.CompanyAccess(), run.CompanyId, cancellationToken);
                if (company.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, company.Error);
                }

                var everyone = await AllEmployeesAsync(registry, http, run, cancellationToken);
                if (everyone.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, everyone.Error);
                }

                // Os mesmos vínculos e alertas da folha: quem saiu antes e não tem nada gravado não entra.
                var members = await payroll.MembersAsync(
                    run.Id, [.. everyone.Value.Select(Facts)], cancellationToken);
                List<EmployeeView> included = [.. everyone.Value.Where(employee => members.Contains(employee.Id))];
                List<EmployeeView> shown =
                    [.. included.Where(employee => employmentId is null || employee.Id == employmentId)];
                if (employmentId is not null && shown.Count == 0)
                {
                    return Failure(RunErrors.EmploymentNotInRun);
                }

                // A folha inteira mesmo para um só: o CPF repetido depende de todos.
                var results = await calculation.ResultsAsync(
                    run.Id, [.. included.Select(Subject)], cancellationToken);
                var lines = await payroll.LinesAsync(run, [.. shown.Select(Facts)], cancellationToken);
                return Results.Ok(PayrollPayslips.Response(run, company.Value, shown, lines, results));
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView)
            .RequirePermission(PermissionCatalog.PayrollPayslipsView);

        // Leitura: esta folha contra a da competência anterior, pelos resultados gravados.
        runs.MapGet("/{id:guid}/comparison", async (
                Guid id, RegistryService registry, PayrollRunService payroll, PayrollCalculationService calculation,
                HttpContext http, CancellationToken cancellationToken) =>
            {
                var found = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (found.IsFailure)
                {
                    return Failure(found.Error);
                }

                var run = found.Value;
                var access = http.CompanyAccess();
                var everyone = await AllEmployeesAsync(registry, http, run, cancellationToken);
                if (everyone.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, everyone.Error);
                }

                var competence = Competencia.Parse(run.Competence).Value;
                if (!competence.HasPrevious)
                {
                    return Failure(RunErrors.NoPreviousCompetence);
                }

                // Com o salário da competência anterior, para saber se o resultado de lá ainda vale.
                var earlier = await registry.ListAllEmployeesAsync(
                    access, run.CompanyId, competence.Previous(), cancellationToken);
                if (earlier.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, earlier.Error);
                }

                var comparison = await calculation.CompareAsync(
                    run.Id, [.. everyone.Value.Select(Subject)], [.. earlier.Value.Select(Subject)],
                    cancellationToken);
                return Results.Ok(PayrollComparisons.Response(run, everyone.Value, comparison));
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        // Prévia: os lançamentos da competência anterior que podem vir para esta folha.
        runs.MapGet("/{id:guid}/previous-entries", async (
                Guid id, RegistryService registry, PayrollRunService payroll, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                var found = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (found.IsFailure)
                {
                    return Failure(found.Error);
                }

                var everyone = await AllEmployeesAsync(registry, http, found.Value, cancellationToken);
                if (everyone.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, everyone.Error);
                }

                var preview = await payroll.PreviousEntriesAsync(
                    Scope(http), id, [.. everyone.Value.Select(Facts)], cancellationToken);
                if (preview.IsFailure)
                {
                    return Failure(preview.Error);
                }

                var people = everyone.Value.ToDictionary(employee => employee.Id);
                return Results.Ok(new
                {
                    preview.Value.PreviousCompetence,
                    preview.Value.PreviousRunId,
                    items = preview.Value.Items.Select(item => new
                    {
                        employment = new
                        {
                            people[item.EmploymentId].Id,
                            people[item.EmploymentId].Name,
                            people[item.EmploymentId].Cpf
                        },
                        entries = Entries(item.Entries),
                        item.SourceVersion,
                        skip = item.Skip is { } reason ? SkipName(reason) : null
                    })
                });
            })
            .RequirePermission(PermissionCatalog.PayrollRunsView);

        runs.MapPost("/{id:guid}/previous-entries", async (
                Guid id, CopyEntriesBody body, RegistryService registry, PayrollRunService payroll,
                HttpContext http, CancellationToken cancellationToken) =>
            {
                var found = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (found.IsFailure)
                {
                    return Failure(found.Error);
                }

                var everyone = await AllEmployeesAsync(registry, http, found.Value, cancellationToken);
                if (everyone.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, everyone.Error);
                }

                var outcome = await payroll.CopyPreviousEntriesAsync(
                    Scope(http), id, [.. everyone.Value.Select(Facts)],
                    [.. (body.Items ?? []).OfType<CopySelectionBody>()
                        .Select(item => new CopySelection(item.EmploymentId, item.SourceVersion))],
                    http.RequiredAccess().UserId.Value, cancellationToken);
                return outcome.IsFailure
                    ? Failure(outcome.Error)
                    : Results.Ok(new
                    {
                        outcome.Value.Copied,
                        skipped = outcome.Value.Skipped.Select(item =>
                            new { item.EmploymentId, reason = SkipName(item.Reason) })
                    });
            })
            .RequirePermission(PermissionCatalog.PayrollRunsEdit);

        runs.MapPut("/{id:guid}/movements/{employmentId:guid}", async (
                Guid id, Guid employmentId, MovementBody body, RegistryService registry, PayrollRunService payroll,
                HttpContext http, CancellationToken cancellationToken) =>
            {
                var run = await payroll.FindAsync(Scope(http), id, cancellationToken);
                if (run.IsFailure)
                {
                    return Failure(run.Error);
                }

                var employee = await registry.FindEmployeeAsync(
                    http.CompanyAccess(), employmentId, cancellationToken,
                    Competencia.Parse(run.Value.Competence).Value);
                if (employee.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status404NotFound, employee.Error);
                }

                var saved = await payroll.SaveMovementAsync(
                    Scope(http), id, Facts(employee.Value.Employee), body.Data(), body.Version,
                    http.RequiredAccess().UserId.Value, cancellationToken);
                return saved.IsFailure
                    ? Failure(saved.Error)
                    : Results.Ok(Row(employee.Value.Employee, saved.Value));
            })
            .RequirePermission(PermissionCatalog.PayrollRunsEdit);

        // Sem o token da requisição de propósito: a desconexão do cliente não cancela o cálculo.
        runs.MapPost("/{id:guid}/calculate", async (
                Guid id, CalculateBody body, RegistryService registry, PayrollRunService payroll,
                PayrollCalculationService calculation, HttpContext http) =>
            {
                var run = await payroll.FindAsync(Scope(http), id, CancellationToken.None);
                if (run.IsFailure)
                {
                    return Failure(run.Error);
                }

                var calculated = await calculation.CalculateAsync(
                    Scope(http), id,
                    async () =>
                    {
                        var employees = await AllEmployeesAsync(registry, http, run.Value, CancellationToken.None);
                        return employees.IsFailure
                            ? Result.Failure<IReadOnlyList<CalculationSubject>>(RunErrors.CompanyNotFound)
                            : Result.Success<IReadOnlyList<CalculationSubject>>(
                                [.. employees.Value.Select(Subject)]);
                    },
                    body.EmploymentIds, body.IdempotencyKey, http.UserId());
                if (calculated.IsFailure)
                {
                    return Failure(calculated.Error);
                }

                var summary = calculated.Value;
                return Results.Ok(new
                {
                    summary.JobId,
                    summary.RunId,
                    summary.State,
                    summary.Replayed,
                    summary.Counts.Calculated,
                    summary.Counts.Unchanged,
                    summary.Counts.Blocked,
                    summary.Counts.OffPayroll
                });
            })
            .RequirePermission(PermissionCatalog.PayrollRunsCalculate);
    }

    // Todos os vínculos admitidos até o fim da competência, com o salário dela, na ordem da folha.
    private static Task<Result<IReadOnlyList<EmployeeView>>> AllEmployeesAsync(
        RegistryService registry, HttpContext http, RunView run, CancellationToken cancellationToken) =>
        registry.ListAllEmployeesAsync(
            http.CompanyAccess(), run.CompanyId, Competencia.Parse(run.Competence).Value, cancellationToken);

    internal static CalculationSubject Subject(EmployeeView employee) => new(
        employee.Id, CompanyId.From(employee.CompanyId).Value, employee.AdmissionDate, new Money(employee.BaseSalary),
        employee.Cpf, employee.TerminationDate);

    internal static object Totals(CalculationTotals totals) => new
    {
        earnings = totals.Earnings.Amount,
        deductions = totals.Deductions.Amount,
        inss = totals.Inss.Amount,
        irrf = totals.Irrf.Amount,
        net = totals.Net.Amount,
        fgts = totals.Fgts.Amount
    };

    private static RunScope Scope(HttpContext http) => new(http.CompanyAccess().Only);

    private static EmploymentFacts Facts(EmployeeView employee) =>
        new(employee.Id, CompanyId.From(employee.CompanyId).Value, employee.AdmissionDate, employee.TerminationDate);

    private static IResult Changes(Result<MovementChangePage> result)
    {
        if (result.IsFailure)
        {
            return Failure(result.Error);
        }

        var history = result.Value;
        return Results.Ok(new
        {
            items = history.Items.Select(change => new
            {
                change.Id,
                change.RunId,
                change.CompanyId,
                change.Competence,
                change.EmploymentId,
                change.ChangedBy,
                change.ChangedAt,
                before = change.Before is null ? null : Snapshot(change.Before),
                after = Snapshot(change.After)
            }),
            total = history.Total,
            page = history.Page,
            pageSize = history.PageSize
        });
    }

    private static object Snapshot(MovementSnapshot movement) => new
    {
        movement.Dependents,
        monthSalary = movement.MonthSalary?.Amount,
        movement.MonthSalaryReason,
        movement.OffPayroll,
        movement.OffPayrollReason,
        entries = Entries(movement.Entries)
    };

    private static IEnumerable<object> Entries(IReadOnlyList<EntryContent> entries) => entries.Select(entry => new
    {
        entry.Description,
        type = entry.Type == EntryType.Earning ? "earning" : "deduction",
        amount = entry.Amount.Amount,
        entry.Inss,
        entry.Irrf,
        entry.Fgts
    });

    private static IResult Failure(Error error)
    {
        var status = error == RunErrors.CompanyNotFound || error == RunErrors.RunNotFound
            || error == RunErrors.EmploymentNotInRun
                ? StatusCodes.Status404NotFound
                : error == RunErrors.RunExists || error == RunErrors.VersionConflict
                    || error == RunErrors.EmploymentTerminated
                    || error == CalculationErrors.InProgress || error == CalculationErrors.KeyReused
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status400BadRequest;
        return Problems.Result(status, error);
    }

    private static object Summary(RunView run) => new
    {
        run.Id,
        run.CompanyId,
        run.Competence,
        run.Kind,
        run.PaymentMonth,
        run.State,
        warnings = Coded(run.Warnings)
    };

    internal static IEnumerable<object> Coded(IReadOnlyList<string> codes) => codes.Select(code => new { code });

    private static object SheetRow(EmployeeView employee, MovementLine line, LineStatus status) => new
    {
        employment = Employment(employee),
        movement = Movement(line),
        warnings = Coded([.. line.Warnings.Union(status.Warnings)]),
        impediments = Coded([.. line.Impediments.Union(status.Impediment is { } code ? [code] : [])]),
        situation = SituationName(status.Situation),
        status.CalculationId,
        @checked = status.Checked,
        totals = status.Totals is null ? null : Totals(status.Totals)
    };

    internal static string SituationName(LineSituation situation) => situation switch
    {
        LineSituation.NotCalculated => "not_calculated",
        LineSituation.Blocked => "blocked",
        LineSituation.Current => "current",
        LineSituation.Outdated => "outdated",
        LineSituation.Termination => "termination",
        _ => throw new InvalidOperationException("Unknown situation.")
    };

    private static object Row(EmployeeView employee, MovementLine line) => new
    {
        employment = Employment(employee),
        movement = Movement(line),
        warnings = Coded(line.Warnings),
        impediments = Coded(line.Impediments)
    };

    private static object Employment(EmployeeView employee) => new
    {
        employee.Id,
        employee.Name,
        employee.Cpf,
        employee.JobTitle,
        employee.AdmissionDate,
        employee.BaseSalary
    };

    private static object Movement(MovementLine line) => new
    {
        line.Version,
        line.Content.Dependents,
        monthSalary = line.Content.MonthSalary?.Amount,
        line.Content.MonthSalaryReason,
        line.Content.OffPayroll,
        line.Content.OffPayrollReason,
        entries = Entries(line.Content.Entries)
    };

    private static string SkipName(CopySkip skip) => skip switch
    {
        CopySkip.HasMovement => "has_movement",
        CopySkip.PreviousOffPayroll => "previous_off_payroll",
        CopySkip.SourceChanged => "source_changed",
        CopySkip.NothingToCopy => "nothing_to_copy",
        _ => throw new InvalidOperationException("Unknown reason.")
    };
}
