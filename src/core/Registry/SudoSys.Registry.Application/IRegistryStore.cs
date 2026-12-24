using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Application;

public enum SaveOutcome
{
    Saved,
    DuplicateCnpj,
    DuplicateCpf,
    DuplicateEmployment,
    Conflict
}

/// <summary>Transação aberta; descartada sem <see cref="CommitAsync"/>, desfaz tudo.</summary>
public interface IRegistryTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Dados do Escritório corrente.</summary>
public interface IRegistryStore
{
    OfficeId OfficeId { get; }

    Task<(IReadOnlyList<Company> Items, int Total)> ListCompaniesAsync(
        CompanyAccess access, int skip, int take, CancellationToken cancellationToken);

    Task<(IReadOnlyList<(Employment Employment, Person Person)> Items, int Total)> ListEmploymentsAsync(
        CompanyAccess access, CompanyId? companyId, DateOnly? admittedUpTo, int skip, int take,
        CancellationToken cancellationToken);

    /// <summary>Todos, na mesma ordem da listagem, numa leitura só.</summary>
    Task<IReadOnlyList<(Employment Employment, Person Person)>> ListAllEmploymentsAsync(
        CompanyAccess access, CompanyId companyId, DateOnly? admittedUpTo, CancellationToken cancellationToken);

    Task<Company?> FindCompanyAsync(CompanyId id, CancellationToken cancellationToken);

    Task<(Employment Employment, Person Person)?> FindEmploymentAsync(
        EmploymentId id, CancellationToken cancellationToken);

    Task<Person?> FindPersonByCpfAsync(Cpf cpf, CancellationToken cancellationToken);

    Task<IReadOnlyList<Person>> ListPeopleByCpfAsync(
        IReadOnlyCollection<Cpf> cpfs, CancellationToken cancellationToken);

    /// <summary>Quais das pessoas já têm algum vínculo, ativo ou não, na empresa.</summary>
    Task<IReadOnlySet<PersonId>> ListEmployedAtAsync(
        CompanyId companyId, IReadOnlyCollection<PersonId> ids, CancellationToken cancellationToken);

    Task<CompanyId?> FindCompanyIdByCnpjAsync(Cnpj cnpj, CancellationToken cancellationToken);

    Task<bool> IsEmployedWithinAsync(PersonId id, CompanyAccess access, CancellationToken cancellationToken);

    Task<bool> IsEmployedOutsideAsync(PersonId id, CompanyAccess access, CancellationToken cancellationToken);

    /// <summary>Da alteração mais recente à mais antiga.</summary>
    Task<(IReadOnlyList<HistoryEntry> Items, int Total)> ListHistoryAsync(
        HistoryFilter filter, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Abre uma transação e trava a empresa: quem também pedir a trava espera o fim dela.</summary>
    Task<IRegistryTransaction> LockCompanyAsync(CompanyId id, CancellationToken cancellationToken);

    void Add(Company company);

    void Add(Person person);

    void Add(Employment employment);

    void Add(IReadOnlyList<FieldChange> changes);

    /// <summary>
    /// Regrava a pessoa sem mudar dados, para a versão dela avançar: quem a leu antes passa a conflitar.
    /// </summary>
    void Touch(Person person);

    /// <summary>Versão da linha, para recusar edição sobre leitura velha.</summary>
    uint VersionOf(object entity);

    Task<SaveOutcome> SaveAsync(CancellationToken cancellationToken);
}
