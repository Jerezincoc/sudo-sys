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

    /// <param name="subjects">Todos os vínculos da folha, com o salário da competência.</param>
    /// <param name="selection">Vínculos a calcular; nulo calcula todos.</param>
    public async Task<Result<CalculationSummary>> CalculateAsync(
        RunScope scope, Guid runId, IReadOnlyList<CalculationSubject> subjects, IReadOnlyList<Guid>? selection,
        string? idempotencyKey, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(subjects);
        var run = await runs.FindRunAsync(runId, CancellationToken.None);
        if (run is null || !scope.Allows(run.CompanyId))
        {
            return Result.Failure<CalculationSummary>(RunErrors.RunNotFound);
        }

        var key = idempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.KeyInvalid);
        }

        var included = subjects
            .Where(subject => subject.CompanyId == run.CompanyId && subject.AdmissionDate <= run.LastDayOfCompetence)
            .ToDictionary(subject => subject.EmploymentId);
        var chosen = selection?.Distinct().Order().ToList();
        if (chosen is { Count: 0 })
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.SelectionEmpty);
        }

        if (chosen?.Exists(id => !included.ContainsKey(id)) == true)
        {
            return Result.Failure<CalculationSummary>(RunErrors.EmploymentNotInRun);
        }

        await using var held = await store.TryLockAsync(run);
        if (held is null)
        {
            return Result.Failure<CalculationSummary>(CalculationErrors.InProgress);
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
