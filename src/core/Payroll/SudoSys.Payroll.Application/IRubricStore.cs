using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

public sealed record StoredRubric(Rubric Rubric, IReadOnlyList<RubricVersion> Versions);

public interface IRubricStore
{
    OfficeId OfficeId { get; }

    /// <summary>Todas as rubricas do Escritório com todas as versões.</summary>
    Task<IReadOnlyList<StoredRubric>> LoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Roda <paramref name="work"/> com o catálogo do Escritório travado: duas gravações ao mesmo tempo
    /// poderiam, juntas, fechar um ciclo que nenhuma vê sozinha. Grava só se o resultado for sucesso.
    /// </summary>
    Task<Result<T>> ChangeAsync<T>(Func<Task<Result<T>>> work, CancellationToken cancellationToken);

    void Add(Rubric rubric);

    void Add(RubricVersion version);
}
