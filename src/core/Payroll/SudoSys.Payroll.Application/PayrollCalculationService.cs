using System.Security.Cryptography;
using System.Text;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public sealed record CalculationSummary(Guid JobId, Guid RunId, string State, bool Replayed, JobCounts Counts);

public enum CalculationStatus
{
    Current,

    /// <summary>Alguma entrada, tabela ou a versão do cálculo mudou depois.</summary>
    Outdated,

    /// <summary>Há um resultado mais novo do mesmo vínculo na folha.</summary>
    Superseded
}

public enum LineSituation
{
    NotCalculated,

    /// <summary>Com as entradas atuais o vínculo não pode ser calculado.</summary>
    Blocked,

    Current,
    Outdated,

    /// <summary>Mês da saída: à espera do cálculo da rescisão, sem valores.</summary>
    Termination
}

/// <summary>
/// Como está o cálculo de um vínculo. <see cref="Totals"/> é o do resultado vigente, mesmo desatualizado ou
/// impedido; quem está fora da folha não tem nenhum.
/// </summary>
public sealed record LineStatus(
    LineSituation Situation, bool OffPayroll, Guid? CalculationId, CalculationTotals? Totals, bool Checked,
    IReadOnlyList<string> Warnings, string? Impediment);

/// <summary>Contagem por situação; as situações somam <see cref="Lines"/>.</summary>
public sealed record SheetCounts(
    int Lines, int Current, int Outdated, int Blocked, int NotCalculated, int OffPayroll, int Checked,
    int Termination);

/// <summary>A folha inteira; os totais somam as linhas atuais e desatualizadas.</summary>
public sealed record SheetStatus(
    IReadOnlyDictionary<Guid, LineStatus> Lines, CalculationTotals Totals, SheetCounts Counts);

/// <summary>
/// A situação da folha com os resultados gravados das linhas atuais e desatualizadas, e as tabelas já
/// conferidas no texto oficial.
/// </summary>
public sealed record SheetResults(
    SheetStatus Sheet, IReadOnlyDictionary<Guid, CalculationDetail> Calculations,
    IReadOnlyCollection<(string Tax, Competencia EffectiveFrom)> VerifiedTables);

public enum PreviousStatus
{
    /// <summary>Não há folha da empresa na competência anterior.</summary>
    Missing,

    /// <summary>A folha existe, mas não tem nenhum resultado gravado.</summary>
    NotCalculated,

    Available
}

/// <summary>A folha comparada com a da competência anterior; sem ela, não há linhas.</summary>
public sealed record RunComparison(
    string PreviousCompetence, Guid? PreviousRunId, PreviousStatus PreviousStatus,
    IReadOnlyList<ComparisonLine> Lines,
    int LeftOut = 0);

/// <summary>Um resultado com a folha a que pertence.</summary>
public sealed record FoundCalculation(RunView Run, CalculationDetail Calculation);

/// <summary>
/// Cálculo da folha executado na própria requisição. Não recebe token de cancelamento de propósito: quem
/// fecha a tela não deixa a folha pela metade.
/// </summary>
public sealed class PayrollCalculationService(
    IRunStore runs, ICalculationStore store, ILegalTableStore legalTables, TimeProvider time)
{
    public const int MaxKeyLength = 100;

    /// <param name="loadSubjects">
    /// Lê todos os vínculos da folha, com o salário da competência. Só é chamada com o lock obtido: um pedido
    /// atrasado não grava o salário que leu antes por cima do que outro acabou de calcular.
    /// </param>
    /// <param name="selection">Vínculos a calcular; nulo calcula todos.</param>
    public async Task<Result<CalculationSummary>> CalculateAsync(
        RunScope scope, Guid runId, Func<Task<Result<IReadOnlyList<CalculationSubject>>>> loadSubjects,
        IReadOnlyList<Guid>? selection, string? idempotencyKey, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(loadSubjects);
        var run = await runs.FindRunAsync(runId, CancellationToken.None);
        if (run is null || !scope.Allows(run.CompanyId))
        {
            return Result.Failure<CalculationSummary>(RunErrors.RunNotFound);
        }

        var key = idempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength || key.Any(char.IsControl))
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.KeyInvalid);
        }

        var chosen = selection?.Distinct().Order().ToList();
        if (chosen is { Count: 0 })
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.SelectionEmpty);
        }

        await using var held = await store.TryLockAsync(run);
        if (held is null)
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.InProgress);
        }

        var subjects = await loadSubjects();
        if (subjects.IsFailure)
        {
            return Result.Failure<CalculationSummary>(subjects.Error);
        }

        var admitted = subjects.Value
            .Where(subject => subject.CompanyId == run.CompanyId && subject.AdmissionDate <= run.LastDayOfCompetence)
            .ToList();
        var members = await PayrollRunService.MembersAsync(
            runs, run, [.. admitted.Select(subject => (subject.EmploymentId, subject.TerminationDate))],
            CancellationToken.None);
        var included = admitted.Where(subject => members.Contains(subject.EmploymentId))
            .ToDictionary(subject => subject.EmploymentId);
        if (chosen?.Exists(id => !included.ContainsKey(id)) == true)
        {
            return Result.Failure<CalculationSummary>(RunErrors.EmploymentNotInRun);
        }

        var start = await held.StartAsync(new JobRequest(key, SelectionHash(chosen), userId, time.GetUtcNow()));
        if (start.Outcome == JobStartOutcome.KeyReused)
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.KeyReused);
        }

        if (start.Outcome == JobStartOutcome.Replay)
        {
            return Result.Success(Summary(run.Id, start.JobId, start.Counts!, replayed: true));
        }

        try
        {
            var counts = await RunAsync(held, start.JobId, run, included, chosen, userId);
            return Result.Success(Summary(run.Id, start.JobId, counts, replayed: false));
        }
        catch
        {
            await TryFailAsync(held, start.JobId);
            throw;
        }
    }

    /// <summary>A situação de cada vínculo, sempre com as entradas de agora.</summary>
    /// <param name="subjects">Todos os vínculos da folha: os totais e o CPF repetido dependem de todos.</param>
    public async Task<SheetStatus> SheetAsync(
        Guid runId, IReadOnlyList<CalculationSubject> subjects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        var run = await runs.FindRunAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        var ids = subjects.Select(subject => subject.EmploymentId).ToList();
        var contents = await PayrollRunService.ContentsAsync(runs, run, ids, cancellationToken);
        var legal = await legalTables.LoadAsync(cancellationToken);
        var stored = await store.CurrentAsync(run.Id, ids, cancellationToken);
        var repeated = subjects.GroupBy(subject => subject.Cpf).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet();

        var lines = subjects.ToDictionary(subject => subject.EmploymentId, subject => Status(
            PayrollEvaluator.Evaluate(
                run, subject, contents[subject.EmploymentId].Content, legal, RoundingPolicy.Provisional),
            stored.GetValueOrDefault(subject.EmploymentId),
            repeated.Contains(subject.Cpf)));

        var summed = lines.Values
            .Where(line => line.Situation is LineSituation.Current or LineSituation.Outdated)
            .Select(line => line.Totals!).ToList();
        Money Sum(Func<CalculationTotals, Money> value) =>
            summed.Aggregate(Money.Zero, (sum, totals) => sum + value(totals));
        int Count(LineSituation situation) => lines.Values.Count(line => line.Situation == situation);
        var offPayroll = lines.Values.Count(line => line.OffPayroll);
        return new SheetStatus(
            lines,
            new CalculationTotals(
                Sum(totals => totals.Earnings), Sum(totals => totals.Deductions), Sum(totals => totals.Inss),
                Sum(totals => totals.Irrf), Sum(totals => totals.Net), Sum(totals => totals.Fgts)),
            new SheetCounts(
                lines.Count, Count(LineSituation.Current), Count(LineSituation.Outdated),
                Count(LineSituation.Blocked), Count(LineSituation.NotCalculated) - offPayroll, offPayroll,
                lines.Values.Count(line => line.Checked), Count(LineSituation.Termination)));
    }

    /// <summary>Os resultados como foram gravados, para o holerite. Nada é recalculado nem alterado.</summary>
    public async Task<SheetResults> ResultsAsync(
        Guid runId, IReadOnlyList<CalculationSubject> subjects, CancellationToken cancellationToken)
    {
        var sheet = await SheetAsync(runId, subjects, cancellationToken);
        // Pelo id que a situação viu: um recálculo concorrente não mistura resultado novo com situação velha.
        var ids = sheet.Lines.Values
            .Where(line => line.Situation is LineSituation.Current or LineSituation.Outdated)
            .Select(line => line.CalculationId!.Value).ToList();
        var calculations = await store.FindManyAsync(ids, cancellationToken);
        var legal = await legalTables.LoadAsync(cancellationToken);
        return new SheetResults(sheet, calculations, legal.Verified);
    }

    /// <summary>
    /// Compara com a folha da competência anterior, da mesma empresa e tipo, pelos resultados gravados. Nada é
    /// recalculado nem alterado.
    /// </summary>
    /// <param name="subjects">Todos os vínculos desta folha, na ordem dela.</param>
    /// <param name="earlierSubjects">Todos os vínculos da folha anterior, com o salário daquela competência.</param>
    public async Task<RunComparison> CompareAsync(
        Guid runId, IReadOnlyList<CalculationSubject> subjects, IReadOnlyList<CalculationSubject> earlierSubjects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(earlierSubjects);
        var run = await runs.FindRunAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        var competence = run.Competence.Previous();
        var earlier = await runs.FindRunAsync(run.CompanyId, competence, run.Kind, cancellationToken);
        if (earlier is null)
        {
            return new RunComparison(competence.ToString(), null, PreviousStatus.Missing, []);
        }

        // Os mesmos vínculos que cada folha mostra.
        async Task<SheetStatus> MembersSheetAsync(PayrollRun of, IReadOnlyList<CalculationSubject> all)
        {
            var members = await PayrollRunService.MembersAsync(
                runs, of, [.. all.Select(subject => (subject.EmploymentId, subject.TerminationDate))],
                cancellationToken);
            return await SheetAsync(
                of.Id, [.. all.Where(subject => members.Contains(subject.EmploymentId))], cancellationToken);
        }

        var sheet = await MembersSheetAsync(run, subjects);
        var before = await MembersSheetAsync(earlier, earlierSubjects);
        var stored = await store.FindManyAsync(
            [.. sheet.Lines.Values.Concat(before.Lines.Values)
                .Where(line => line.CalculationId is not null).Select(line => line.CalculationId!.Value)],
            cancellationToken);
        // Quem saiu até o fim da competência não está na folha, ainda que conste nela pelo que já tinha gravado.
        var departedNow = Departed(run, subjects);
        var departedBefore = Departed(earlier, earlierSubjects);
        ComparisonInput? Input(SheetStatus status, HashSet<Guid> departed, Guid employmentId) =>
            departed.Contains(employmentId)
                ? new ComparisonInput(LineSituation.NotCalculated, false, null, Terminated: true)
                : status.Lines.TryGetValue(employmentId, out var line)
                    ? new ComparisonInput(
                        line.Situation, line.OffPayroll,
                        line.CalculationId is { } id ? stored[id].Data : null)
                    : null;
        List<ComparisonLine> lines =
        [
            .. subjects.Select(subject => subject.EmploymentId)
                .Union(earlierSubjects.Select(subject => subject.EmploymentId))
                .Select(id => PayrollComparison.Line(
                    id, Input(sheet, departedNow, id), Input(before, departedBefore, id)))
                .OfType<ComparisonLine>()
        ];
        // Desligados que ainda constam numa das folhas (pelo que já tinham gravado) e não têm linha aqui.
        var leftOut = departedNow.Union(departedBefore)
            // O espelho da rescisão é esperado no mês da saída: só conta quem sobrou por registro antigo.
            .Where(id => Recorded(sheet, id) || Recorded(before, id))
            .Except(lines.Select(line => line.EmploymentId))
            .Count();
        return new RunComparison(
            competence.ToString(), earlier.Id,
            before.Lines.Values.Any(line => line.CalculationId is not null)
                ? PreviousStatus.Available
                : PreviousStatus.NotCalculated,
            lines, leftOut);
    }

    private static bool Recorded(SheetStatus sheet, Guid employmentId) =>
        sheet.Lines.TryGetValue(employmentId, out var line) && line.Situation != LineSituation.Termination;

    private static HashSet<Guid> Departed(PayrollRun run, IReadOnlyList<CalculationSubject> subjects) =>
        subjects.Where(subject => PayrollEvaluator.Departed(run, subject.TerminationDate))
            .Select(subject => subject.EmploymentId).ToHashSet();

    private static LineStatus Status(LineEvaluation line, StoredCalculation? stored, bool repeatedCpf)
    {
        var shown = line.OffPayroll || line.Termination ? null : stored;
        var situation = line.Termination ? LineSituation.Termination
            : line.OffPayroll ? LineSituation.NotCalculated
            : line.Impediment is not null ? LineSituation.Blocked
            : shown is null ? LineSituation.NotCalculated
            : shown.Fingerprint == line.Calculation!.Fingerprint ? LineSituation.Current
            : LineSituation.Outdated;
        var warnings = new List<string>(line.Warnings);
        // Só alerta: o líquido negativo é permitido.
        if (shown?.Totals.Net < Money.Zero)
        {
            warnings.Add("payroll.net_negative");
        }

        if (repeatedCpf)
        {
            warnings.Add("payroll.duplicate_cpf");
        }

        return new LineStatus(
            situation, line.OffPayroll, shown?.Id, shown?.Totals,
            situation == LineSituation.Current && shown!.Checked, warnings, line.Impediment);
    }

    /// <summary>Resultado de folha fora do alcance é como se não existisse.</summary>
    public async Task<Result<FoundCalculation>> FindAsync(
        RunScope scope, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var calculation = await store.FindAsync(id, cancellationToken);
        var run = calculation is null ? null : await runs.FindRunAsync(calculation.RunId, cancellationToken);
        return calculation is null || run is null || !scope.Allows(run.CompanyId)
            ? Result.Failure<FoundCalculation>(CalculationErrors.NotFound)
            : Result.Success(new FoundCalculation(PayrollRunService.View(run), calculation));
    }

    /// <param name="subject">O vínculo como está hoje no Cadastro.</param>
    public async Task<CalculationStatus> StatusAsync(
        FoundCalculation found, CalculationSubject subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(subject);
        var calculation = found.Calculation;
        if (calculation.ReplacedAtUtc is not null)
        {
            return CalculationStatus.Superseded;
        }

        var run = await runs.FindRunAsync(calculation.RunId, cancellationToken)
            ?? throw new InvalidOperationException("The payroll run no longer exists.");
        if (subject.CompanyId != run.CompanyId || subject.AdmissionDate > run.LastDayOfCompetence)
        {
            return CalculationStatus.Outdated;
        }

        var contents = await PayrollRunService.ContentsAsync(runs, run, [subject.EmploymentId], cancellationToken);
        var line = PayrollEvaluator.Evaluate(
            run, subject, contents[subject.EmploymentId].Content,
            await legalTables.LoadAsync(cancellationToken), RoundingPolicy.Provisional);
        return line.Calculation?.Fingerprint == calculation.Data.Fingerprint
            ? CalculationStatus.Current
            : CalculationStatus.Outdated;
    }

    /// <summary>
    /// Marca ou desmarca a conferência. Só o resultado atual pode ser marcado; desmarcar é sempre aceito.
    /// Repetir a marca que já vale não grava nada.
    /// </summary>
    public async Task<Result> SetCheckAsync(
        FoundCalculation found, CalculationSubject subject, bool check, Guid userId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (check)
        {
            var status = await StatusAsync(found, subject, cancellationToken);
            if (status != CalculationStatus.Current)
            {
                return Result.Failure(status == CalculationStatus.Superseded
                    ? CalculationErrors.Superseded
                    : CalculationErrors.Outdated);
            }
        }

        if ((found.Calculation.Check?.Checked ?? false) != check)
        {
            await store.AddCheckAsync(
                found.Calculation.Id, new CheckMark(check, userId, time.GetUtcNow()), cancellationToken);
        }

        return Result.Success();
    }

    private async Task<JobCounts> RunAsync(
        ICalculationLock held, Guid jobId, PayrollRun run, Dictionary<Guid, CalculationSubject> included,
        List<Guid>? chosen, Guid userId)
    {
        var ids = chosen ?? [.. included.Keys];
        var contents = await PayrollRunService.ContentsAsync(runs, run, ids, CancellationToken.None);
        var legal = await legalTables.LoadAsync(CancellationToken.None);
        var current = await store.CurrentAsync(run.Id, ids, CancellationToken.None);

        var results = new List<(Guid, CalculationData)>();
        int unchanged = 0, blocked = 0, offPayroll = 0;
        foreach (var id in ids)
        {
            var line = PayrollEvaluator.Evaluate(
                run, included[id], contents[id].Content, legal, RoundingPolicy.Provisional);
            // Sem cálculo de rescisão, a linha do mês da saída não entra em nenhuma contagem.
            if (line.Termination)
            {
                continue;
            }

            if (line.OffPayroll)
            {
                offPayroll++;
            }
            else if (line.Calculation is not { } data)
            {
                blocked++;
            }
            else if (current.TryGetValue(id, out var stored) && stored.Fingerprint == data.Fingerprint)
            {
                // Mesmas entradas: não há resultado novo, e a conferência continua valendo.
                unchanged++;
            }
            else
            {
                results.Add((id, data));
            }
        }

        var counts = new JobCounts(results.Count, unchanged, blocked, offPayroll);
        await held.CompleteAsync(jobId, results, counts, userId, time.GetUtcNow());
        return counts;
    }

    // Se nem a falha puder ser gravada, o job fica órfão e o próximo cálculo o interrompe.
    private async Task TryFailAsync(ICalculationLock held, Guid jobId)
    {
        try
        {
            await held.FailAsync(jobId, "internal_error", time.GetUtcNow());
        }
#pragma warning disable CA1031 // a exceção original é a que precisa subir
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private static CalculationSummary Summary(Guid runId, Guid jobId, JobCounts counts, bool replayed) =>
        new(jobId, runId, PayrollRunService.StateName(RunState.Calculated), replayed, counts);

    private static string SelectionHash(List<Guid>? chosen) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.ASCII.GetBytes(chosen is null ? "all" : string.Join(',', chosen))));
}
