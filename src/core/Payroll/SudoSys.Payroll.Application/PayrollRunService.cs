using System.Globalization;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

/// <summary>Empresas que quem pede alcança; nulo em <see cref="Only"/> significa todas as do Escritório.</summary>
public sealed record RunScope(IReadOnlySet<CompanyId>? Only)
{
    public static RunScope All { get; } = new((IReadOnlySet<CompanyId>?)null);

    public bool Allows(CompanyId id) => Only is null || Only.Contains(id);
}

/// <summary>O que a Folha precisa saber do vínculo; quem chama lê do Cadastro (OD-013).</summary>
public sealed record EmploymentFacts(
    Guid Id, CompanyId CompanyId, DateOnly AdmissionDate, DateOnly? TerminationDate = null);

public sealed record RunView(
    Guid Id,
    Guid CompanyId,
    string Competence,
    string Kind,
    string PaymentMonth,
    string State,
    IReadOnlyList<string> Warnings);

public sealed record RunPage(IReadOnlyList<RunView> Items, int Total, int Page, int PageSize);

/// <summary>Sem <see cref="Version"/>, nada foi gravado para o vínculo nesta folha.</summary>
public sealed record MovementLine(
    Guid EmploymentId,
    MovementContent Content,
    string? Version,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Impediments);

/// <summary>O movimento inteiro num dos lados de uma alteração.</summary>
public sealed record MovementSnapshot(
    int Dependents,
    Money? MonthSalary,
    string? MonthSalaryReason,
    bool OffPayroll,
    string? OffPayrollReason,
    IReadOnlyList<EntryContent> Entries);

/// <summary>Sem <see cref="Before"/>, foi a primeira gravação.</summary>
public sealed record MovementChangeView(
    Guid Id,
    Guid RunId,
    Guid CompanyId,
    string Competence,
    Guid EmploymentId,
    Guid ChangedBy,
    DateTimeOffset ChangedAt,
    MovementSnapshot? Before,
    MovementSnapshot After);

public sealed record MovementChangePage(IReadOnlyList<MovementChangeView> Items, int Total, int Page, int PageSize);

public sealed class PayrollRunService(IRunStore store, TimeProvider time)
{
    public const int MaxPageSize = 200;

    public async Task<Result<RunView>> CreateAsync(
        RunScope scope, CompanyId companyId, string? competence, string? paymentMonth,
        CancellationToken cancellationToken)
    {
        if (!scope.Allows(companyId))
        {
            return Result.Failure<RunView>(RunErrors.CompanyNotFound);
        }

        var month = Competencia.Parse(competence);
        if (month.IsFailure)
        {
            return Result.Failure<RunView>(month.Error);
        }

        var payment = Competencia.Parse(paymentMonth);
        if (payment.IsFailure)
        {
            return Result.Failure<RunView>(PayslipErrors.PaymentMonthInvalid);
        }

        var run = PayrollRun.Create(store.OfficeId, companyId, month.Value, payment.Value);
        if (run.IsFailure)
        {
            return Result.Failure<RunView>(run.Error);
        }

        store.Add(run.Value);
        return await store.SaveAsync(cancellationToken) == RunSaveOutcome.Saved
            ? Result.Success(View(run.Value))
            : Result.Failure<RunView>(RunErrors.RunExists);
    }

    public async Task<Result<RunPage>> ListAsync(
        RunScope scope, Guid companyId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var company = CompanyId.From(companyId);
        if (company.IsFailure || !scope.Allows(company.Value))
        {
            return Result.Failure<RunPage>(RunErrors.CompanyNotFound);
        }

        if (page < 1 || pageSize is < 1 or > MaxPageSize || page > int.MaxValue / MaxPageSize)
        {
            return Result.Failure<RunPage>(RunErrors.InvalidPage);
        }

        var (items, total) = await store.ListRunsAsync(
            company.Value, (page - 1) * pageSize, pageSize, cancellationToken);
        return Result.Success(new RunPage([.. items.Select(View)], total, page, pageSize));
    }

    /// <summary>Folha fora do alcance é como se não existisse.</summary>
    public async Task<Result<RunView>> FindAsync(RunScope scope, Guid id, CancellationToken cancellationToken)
    {
        var run = await FindRunAsync(scope, id, cancellationToken);
        return run is null ? Result.Failure<RunView>(RunErrors.RunNotFound) : Result.Success(View(run));
    }

    /// <summary>Alterações de movimento de uma empresa ou de um vínculo, da mais recente à mais antiga.</summary>
    public async Task<Result<MovementChangePage>> HistoryAsync(
        RunScope scope, CompanyId? companyId, Guid? employmentId, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > MaxPageSize || page > int.MaxValue / MaxPageSize)
        {
            return Result.Failure<MovementChangePage>(RunErrors.InvalidPage);
        }

        var (items, total) = await store.ListChangesAsync(
            scope, companyId, employmentId, (page - 1) * pageSize, pageSize, cancellationToken);
        return Result.Success(new MovementChangePage(items, total, page, pageSize));
    }

    /// <summary>
    /// Os vínculos que compõem a folha: quem saiu antes da competência fica de fora, a não ser que já tenha
    /// movimento ou cálculo nela, para o registro não sumir sem aviso.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> MembersAsync(
        Guid runId, IReadOnlyList<EmploymentFacts> employments, CancellationToken cancellationToken)
    {
        var run = await store.FindRunAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        return await MembersAsync(
            store, run, [.. employments.Select(employment => (employment.Id, employment.TerminationDate))],
            cancellationToken);
    }

    internal static async Task<IReadOnlySet<Guid>> MembersAsync(
        IRunStore store, PayrollRun run, IReadOnlyList<(Guid Id, DateOnly? TerminationDate)> employments,
        CancellationToken cancellationToken)
    {
        var departed = employments.Where(employment => PayrollEvaluator.Departed(run, employment.TerminationDate))
            .Select(employment => employment.Id).ToHashSet();
        var recorded = departed.Count == 0
            ? new HashSet<Guid>()
            : await store.ListRecordedAsync(run.Id, departed, cancellationToken);
        return employments.Select(employment => employment.Id)
            .Where(id => !departed.Contains(id) || recorded.Contains(id)).ToHashSet();
    }

    /// <summary>
    /// Uma linha por vínculo informado, na mesma ordem; quem chama já filtrou a empresa e a admissão.
    /// </summary>
    public async Task<IReadOnlyList<MovementLine>> LinesAsync(
        RunView view, IReadOnlyList<EmploymentFacts> employments, CancellationToken cancellationToken)
    {
        var run = await store.FindRunAsync(view.Id, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        var ids = employments.Select(employment => employment.Id).ToList();
        var contents = await ContentsAsync(store, run, ids, cancellationToken);

        return [.. employments.Select(employment =>
        {
            var (content, movement, informed) = contents[employment.Id];
            return Line(run, employment, content, movement is null ? null : Version(movement), informed);
        })];
    }

    /// <summary>
    /// O movimento que vale para cada vínculo: o gravado ou, sem ele, o inicial com os dependentes do mês
    /// anterior. A leitura da folha e o cálculo precisam enxergar o mesmo.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, (MovementContent Content, Movement? Saved, bool Informed)>>
        ContentsAsync(
            IRunStore store, PayrollRun run, IReadOnlyCollection<Guid> employmentIds,
            CancellationToken cancellationToken)
    {
        var saved = (await store.ListMovementsAsync(run.Id, employmentIds, cancellationToken))
            .ToDictionary(movement => movement.EmploymentId);
        var earlier = await store.EarlierDependentsAsync(run, employmentIds, cancellationToken);
        return employmentIds.ToDictionary(id => id, id =>
        {
            if (saved.TryGetValue(id, out var movement))
            {
                return (movement.Content, movement, true);
            }

            var informed = earlier.TryGetValue(id, out var dependents);
            return (MovementContent.Initial(dependents), (Movement?)null, informed);
        });
    }

    /// <summary>Grava o movimento inteiro do vínculo; <paramref name="version"/> é nula na primeira vez.</summary>
    public async Task<Result<MovementLine>> SaveMovementAsync(
        RunScope scope, Guid runId, EmploymentFacts employment, MovementData data, string? version, Guid authorId,
        CancellationToken cancellationToken)
    {
        var run = await FindRunAsync(scope, runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<MovementLine>(RunErrors.RunNotFound);
        }

        if (employment.CompanyId != run.CompanyId || employment.AdmissionDate > run.LastDayOfCompetence
            || !(await MembersAsync(store, run, [(employment.Id, employment.TerminationDate)], cancellationToken))
                .Contains(employment.Id))
        {
            return Result.Failure<MovementLine>(RunErrors.EmploymentNotInRun);
        }

        var content = MovementContent.Create(data);
        if (content.IsFailure)
        {
            return Result.Failure<MovementLine>(content.Error);
        }

        var movement = (await store.ListMovementsAsync(run.Id, [employment.Id], cancellationToken)).SingleOrDefault();
        if (version != (movement is null ? null : Version(movement)))
        {
            return Result.Failure<MovementLine>(RunErrors.VersionConflict);
        }

        MovementChange? change;
        if (movement is null)
        {
            (movement, change) = Movement.Create(run, employment.Id, content.Value, authorId, time.GetUtcNow());
            store.Add(movement);
        }
        else
        {
            change = movement.Change(content.Value, authorId, time.GetUtcNow());
        }

        if (change is not null)
        {
            store.Add(change);
            if (await store.SaveAsync(cancellationToken) != RunSaveOutcome.Saved)
            {
                return Result.Failure<MovementLine>(RunErrors.VersionConflict);
            }
        }

        return Result.Success(Line(run, employment, movement.Content, Version(movement), informed: true));
    }

    private static MovementLine Line(
        PayrollRun run, EmploymentFacts employment, MovementContent content, string? version, bool informed)
    {
        var departed = PayrollEvaluator.Departed(run, employment.TerminationDate);
        List<string> warnings = informed ? [] : ["payroll.movement.dependents_not_informed"];
        List<string> impediments = [];
        if (departed)
        {
            // Fora da folha nada é impedido, mas o aviso continua.
            (content.OffPayroll ? warnings : impediments).Add(PayrollEvaluator.EmploymentTerminated);
        }
        else if (PayrollEvaluator.NeedsMonthSalary(run, employment.AdmissionDate, employment.TerminationDate, content))
        {
            impediments.Add(PayrollEvaluator.MonthSalaryRequired);
        }

        return new MovementLine(employment.Id, content, version, warnings, impediments);
    }

    internal static RunView View(PayrollRun run) => new(
        run.Id,
        run.CompanyId.Value,
        run.Competence.ToString(),
        run.Kind switch { RunKind.Monthly => "monthly", _ => throw new InvalidOperationException("Unknown kind.") },
        run.PaymentMonth.ToString(),
        StateName(run.State),
        // Pode ser adiantamento: avisa, não recusa.
        run.PaymentMonth < run.Competence ? ["payroll.payment_before_competence"] : []);

    internal static string StateName(RunState state) => state switch
    {
        RunState.Open => "open",
        RunState.Calculating => "calculating",
        RunState.Calculated => "calculated",
        _ => throw new InvalidOperationException("Unknown state.")
    };

    private string Version(Movement movement) => store.VersionOf(movement).ToString(CultureInfo.InvariantCulture);

    private async Task<PayrollRun?> FindRunAsync(RunScope scope, Guid id, CancellationToken cancellationToken)
    {
        var run = await store.FindRunAsync(id, cancellationToken);
        return run is not null && scope.Allows(run.CompanyId) ? run : null;
    }
}
