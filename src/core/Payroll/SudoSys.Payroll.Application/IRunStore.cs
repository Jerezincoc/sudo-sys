using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public enum RunSaveOutcome
{
    Saved,
    DuplicateRun,
    Conflict
}

/// <summary>Folhas e movimentos do Escritório corrente.</summary>
public interface IRunStore
{
    OfficeId OfficeId { get; }

    Task<PayrollRun?> FindRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A folha da empresa numa competência e tipo, ou nulo.</summary>
    Task<PayrollRun?> FindRunAsync(
        CompanyId companyId, Competencia competence, RunKind kind, CancellationToken cancellationToken);

    Task<(IReadOnlyList<PayrollRun> Items, int Total)> ListRunsAsync(
        CompanyId companyId, int skip, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<Movement>> ListMovementsAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken);

    /// <summary>Dos vínculos informados, os que já têm movimento ou cálculo gravado na folha.</summary>
    Task<IReadOnlySet<Guid>> ListRecordedAsync(
        Guid runId, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken);

    /// <summary>
    /// Dependentes do movimento gravado mais recente antes da competência de <paramref name="run"/>, na mesma
    /// empresa e tipo. Vínculo sem movimento anterior não aparece.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, int>> EarlierDependentsAsync(
        PayrollRun run, IReadOnlyCollection<Guid> employmentIds, CancellationToken cancellationToken);

    /// <summary>Só de folhas ao alcance de <paramref name="scope"/>.</summary>
    Task<(IReadOnlyList<MovementChangeView> Items, int Total)> ListChangesAsync(
        RunScope scope, CompanyId? companyId, Guid? employmentId, int skip, int take,
        CancellationToken cancellationToken);

    void Add(PayrollRun run);

    void Add(Movement movement);

    void Add(MovementChange change);

    /// <summary>Versão da linha, para recusar gravação sobre leitura velha.</summary>
    uint VersionOf(object entity);

    Task<RunSaveOutcome> SaveAsync(CancellationToken cancellationToken);
}
