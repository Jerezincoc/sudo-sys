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

public enum CopySkip
{
    /// <summary>Já há movimento gravado nesta folha: copiar o sobrescreveria.</summary>
    HasMovement,

    /// <summary>Na folha anterior estava fora da folha: aqueles lançamentos não entraram nela.</summary>
    PreviousOffPayroll,

    /// <summary>O movimento de origem mudou depois da prévia.</summary>
    SourceChanged,

    /// <summary>Não há lançamento para copiar.</summary>
    NothingToCopy
}

/// <summary>Os lançamentos de um vínculo na folha anterior; <see cref="Skip"/> diz por que não podem vir.</summary>
public sealed record PreviousEntriesItem(
    Guid EmploymentId, IReadOnlyList<EntryContent> Entries, string SourceVersion, CopySkip? Skip);

public sealed record PreviousEntries(
    string PreviousCompetence, Guid? PreviousRunId, IReadOnlyList<PreviousEntriesItem> Items);

/// <summary>Um escolhido, com a versão do movimento de origem que foi mostrada a quem escolheu.</summary>
public sealed record CopySelection(Guid EmploymentId, string? SourceVersion);

public sealed record SkippedCopy(Guid EmploymentId, CopySkip Reason);

public sealed record CopyOutcome(IReadOnlyList<Guid> Copied, IReadOnlyList<SkippedCopy> Skipped);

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

public sealed class PayrollRunService(IRunStore store, ILegalTableStore legalTables, TimeProvider time)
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

        // Há uma folha por competência e o mês de pagamento não se edita: sem IRRF, ela ficaria impedida para sempre.
        var tables = await legalTables.LoadAsync(cancellationToken);
        if (!tables.Tables.Irrf.Any(table => table.EffectiveFrom <= payment.Value))
        {
            return Result.Failure<RunView>(RunErrors.PaymentMonthWithoutTable);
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
    /// Os vínculos que compõem a folha, incluindo quem saiu no mês dela. Quem saiu antes fica de fora, a não ser
    /// que já tenha movimento ou cálculo nela, para o registro não sumir sem aviso.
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
        var departed = employments.Where(employment => PayrollEvaluator.LeftBefore(run, employment.TerminationDate))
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

        // Saiu até o fim da competência: nada é lançado.
        if (PayrollEvaluator.Departed(run, employment.TerminationDate))
        {
            return Result.Failure<MovementLine>(RunErrors.EmploymentTerminated);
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

    /// <summary>
    /// Prévia da cópia: quem, entre os vínculos informados, tinha lançamento na folha da competência anterior.
    /// Nada é gravado.
    /// </summary>
    public async Task<Result<PreviousEntries>> PreviousEntriesAsync(
        RunScope scope, Guid runId, IReadOnlyList<EmploymentFacts> employments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employments);
        var run = await FindRunAsync(scope, runId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<PreviousEntries>(RunErrors.RunNotFound);
        }

        if (!run.Competence.HasPrevious)
        {
            return Result.Failure<PreviousEntries>(RunErrors.NoPreviousCompetence);
        }

        var competence = run.Competence.Previous();
        var earlier = await store.FindRunAsync(run.CompanyId, competence, run.Kind, cancellationToken);
        if (earlier is null)
        {
            return Result.Success(new PreviousEntries(competence.ToString(), null, []));
        }

        var ids = Receivers(run, employments).Select(item => item.Id).ToList();
        var source = (await store.ListMovementsAsync(earlier.Id, ids, cancellationToken))
            .ToDictionary(movement => movement.EmploymentId);
        var saved = (await store.ListMovementsAsync(run.Id, ids, cancellationToken))
            .Select(movement => movement.EmploymentId).ToHashSet();
        List<PreviousEntriesItem> items = [];
        foreach (var id in ids)
        {
            if (source.TryGetValue(id, out var movement) && movement.Entries.Count > 0)
            {
                CopySkip? skip = saved.Contains(id) ? CopySkip.HasMovement
                    : movement.OffPayroll ? CopySkip.PreviousOffPayroll
                    : null;
                items.Add(new PreviousEntriesItem(id, movement.Content.Entries, Version(movement), skip));
            }
        }

        return Result.Success(new PreviousEntries(competence.ToString(), earlier.Id, items));
    }

    /// <summary>
    /// Copia os lançamentos dos escolhidos pelo mesmo caminho de quem digita, com trilha e versão. Salário do
    /// mês e "fora da folha" são fatos de um mês só e nunca vêm junto.
    /// </summary>
    public async Task<Result<CopyOutcome>> CopyPreviousEntriesAsync(
        RunScope scope, Guid runId, IReadOnlyList<EmploymentFacts> employments,
        IReadOnlyList<CopySelection> selections, Guid authorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selections);
        var preview = await PreviousEntriesAsync(scope, runId, employments, cancellationToken);
        if (preview.IsFailure)
        {
            return Result.Failure<CopyOutcome>(preview.Error);
        }

        if (selections.Count == 0)
        {
            return Result.Failure<CopyOutcome>(CalculationErrors.SelectionEmpty);
        }

        var run = await FindRunAsync(scope, runId, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        var people = Receivers(run, employments).ToDictionary(item => item.Id);
        var chosen = selections.DistinctBy(selection => selection.EmploymentId).ToList();
        // Antes de gravar qualquer um: um estranho na lista recusa o pedido inteiro.
        if (chosen.Exists(selection => !people.ContainsKey(selection.EmploymentId)))
        {
            return Result.Failure<CopyOutcome>(RunErrors.EmploymentNotInRun);
        }

        var available = preview.Value.Items.ToDictionary(item => item.EmploymentId);
        List<Guid> copied = [];
        List<SkippedCopy> skipped = [];
        foreach (var selection in chosen)
        {
            var id = selection.EmploymentId;
            var item = available.GetValueOrDefault(id);
            var skip = item is null ? CopySkip.NothingToCopy
                : item.Skip ?? (item.SourceVersion == selection.SourceVersion ? null : CopySkip.SourceChanged);
            if (skip is { } reason)
            {
                skipped.Add(new SkippedCopy(id, reason));
                continue;
            }

            var dependents = (await ContentsAsync(store, run, [id], cancellationToken))[id].Content.Dependents;
            var data = new MovementData(
                dependents, null, null, false, null,
                [.. item!.Entries.Select(entry => new EntryData(
                    entry.Description, entry.Type, entry.Amount.Amount, entry.Inss, entry.Irrf, entry.Fgts))]);
            var written = await SaveMovementAsync(
                scope, runId, people[id], data, version: null, authorId, cancellationToken);
            if (written.IsSuccess)
            {
                copied.Add(id);
            }
            else if (written.Error == RunErrors.VersionConflict)
            {
                // Alguém gravou no meio do caminho: agora tem movimento.
                skipped.Add(new SkippedCopy(id, CopySkip.HasMovement));
            }
            else
            {
                return Result.Failure<CopyOutcome>(written.Error);
            }
        }

        return Result.Success(new CopyOutcome(copied, skipped));
    }

    // Quem pode receber cópia: os vínculos da folha menos os que saíram até o fim da competência. Esses só ficam
    // nela pelo registro que já têm, e nada novo é lançado para eles.
    private static IEnumerable<EmploymentFacts> Receivers(PayrollRun run, IReadOnlyList<EmploymentFacts> employments) =>
        employments.Where(item => item.CompanyId == run.CompanyId && item.AdmissionDate <= run.LastDayOfCompetence
            && !PayrollEvaluator.Departed(run, item.TerminationDate));

    private static MovementLine Line(
        PayrollRun run, EmploymentFacts employment, MovementContent content, string? version, bool informed)
    {
        // No mês da saída o que estiver gravado não é mostrado: os valores serão os da rescisão.
        if (PayrollEvaluator.ExitMonth(run, employment.TerminationDate))
        {
            return new MovementLine(employment.Id, MovementContent.Initial(0), null, [], []);
        }

        var departed = PayrollEvaluator.Departed(run, employment.TerminationDate);
        List<string> warnings = informed ? [] : ["payroll.movement.dependents_not_informed"];
        List<string> impediments = [];
        if (departed)
        {
            // Fora da folha nada é impedido, mas o aviso continua.
            (content.OffPayroll ? warnings : impediments).Add(PayrollEvaluator.EmploymentTerminated);
        }
        else if (PayrollEvaluator.NeedsMonthSalary(run, employment.AdmissionDate, content))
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
