using SudoSys.Payroll.Domain.Runs;

namespace SudoSys.Payroll.Application;

/// <summary>O resultado vigente de um vínculo, no que a folha precisa para mostrá-lo.</summary>
public sealed record StoredCalculation(
    Guid Id, Guid EmploymentId, string Fingerprint, CalculationTotals Totals, bool Checked);

/// <summary>A última marca de conferência de um resultado.</summary>
public sealed record CheckMark(bool Checked, Guid AuthorId, DateTimeOffset AtUtc);

/// <summary>Um resultado como foi gravado, vigente ou já substituído.</summary>
public sealed record CalculationDetail(
    Guid Id, Guid RunId, Guid EmploymentId, CalculationData Data, Guid CreatedBy, DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ReplacedAtUtc, CheckMark? Check);

public sealed record JobRequest(string IdempotencyKey, string SelectionHash, Guid UserId, DateTimeOffset Now);

public sealed record JobCounts(int Calculated, int Unchanged, int Blocked, int OffPayroll);

public enum JobStartOutcome
{
    Started,

    /// <summary>A chave já concluiu este mesmo pedido: nada a refazer.</summary>
    Replay,

    KeyReused
}

public sealed record JobStart(JobStartOutcome Outcome, Guid JobId = default, JobCounts? Counts = null);

/// <summary>
/// Posse exclusiva do cálculo de uma empresa, competência e tipo (OD-002), presa a uma transação. Descartar
/// sem concluir desfaz tudo o que foi gravado nela.
/// </summary>
public interface ICalculationLock : IAsyncDisposable
{
    /// <summary>
    /// Grava o job em execução fora da transação do cálculo, depois de marcar como interrompido o que tiver
    /// ficado órfão.
    /// </summary>
    Task<JobStart> StartAsync(JobRequest request);

    /// <summary>Substitui os vigentes, grava os resultados e encerra o job, tudo de uma vez.</summary>
    Task CompleteAsync(
        Guid jobId, IReadOnlyList<(Guid EmploymentId, CalculationData Data)> results, JobCounts counts,
        Guid userId, DateTimeOffset now);

    /// <summary>Desfaz os resultados, marca a falha e volta a folha ao estado anterior.</summary>
    Task FailAsync(Guid jobId, string errorCode, DateTimeOffset now);
}

/// <summary>Cálculos gravados do Escritório corrente.</summary>
public interface ICalculationStore
{
    /// <summary>Nulo quando outro cálculo está com o escopo.</summary>
    Task<ICalculationLock?> TryLockAsync(PayrollRun run);

    Task<IReadOnlyDictionary<Guid, StoredCalculation>> CurrentAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken);

    Task<CalculationDetail?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Vários resultados numa leitura só; sem a marca de conferência.</summary>
    Task<IReadOnlyDictionary<Guid, CalculationDetail>> FindManyAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Acrescenta a marca; nada é alterado.</summary>
    Task AddCheckAsync(Guid calculationId, CheckMark mark, CancellationToken cancellationToken);
}
