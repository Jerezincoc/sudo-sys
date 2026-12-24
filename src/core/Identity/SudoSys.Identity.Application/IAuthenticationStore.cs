using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>
/// A autenticação acontece antes de haver um escritório corrente: cada tentativa abre uma unidade de
/// trabalho nova, presa ao escritório informado, e por isso sempre relê do banco.
/// </summary>
public interface IAuthenticationStoreFactory
{
    IAuthenticationStore Open(OfficeId officeId);
}

public interface IAuthenticationStore : IAsyncDisposable
{
    Task<User?> FindUserAsync(UserId id, CancellationToken cancellationToken);

    Task<User?> FindUserByNameAsync(string userName, CancellationToken cancellationToken);

    Task<Role?> FindRoleAsync(RoleId id, CancellationToken cancellationToken);

    /// <summary>O escritório desta unidade de trabalho, se existir.</summary>
    Task<Office?> FindOfficeAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<User>> ListUsersAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Role>> ListRolesAsync(CancellationToken cancellationToken);

    /// <summary>A versão lida de um usuário ou perfil desta unidade de trabalho.</summary>
    string VersionOf(object aggregate);

    /// <summary>Falso quando o nome de usuário já existe, e então nada é gravado.</summary>
    Task<bool> TrySaveNewUserAsync(CancellationToken cancellationToken);

    void Add(Office office);

    void Add(Role role);

    void Add(User user);

    /// <summary>
    /// Grava o primeiro acesso numa transação; falso quando outro escritório já foi criado, e então
    /// nada é gravado.
    /// </summary>
    Task<bool> TrySaveFirstAccessAsync(CancellationToken cancellationToken);

    Task<Session?> FindSessionAsync(SessionId id, CancellationToken cancellationToken);

    Task<RefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken);

    void Add(Session session);

    void Add(RefreshToken token);

    void Add(AccessEvent accessEvent);

    /// <summary>Grava o usuário mesmo sem mudança de valor, para conferir se a leitura ainda vale.</summary>
    void ForceUpdate(User user);

    void ForceUpdate(Session session);

    /// <summary>
    /// Grava na hora, numa transação, a revogação e o evento. Não depende da versão lida, para que
    /// rotações concorrentes não a adiem. Sessão já revogada: nada é gravado.
    /// </summary>
    Task RevokeSessionAsync(
        SessionId id,
        SessionRevocationReason reason,
        DateTimeOffset now,
        AccessEvent accessEvent,
        CancellationToken cancellationToken);

    /// <summary>
    /// Como <see cref="SaveChangesAsync"/> e, na mesma transação e depois dele, revoga as sessões do
    /// usuário sem depender de versão lida.
    /// </summary>
    Task SaveRevokingSessionsAsync(
        UserId userId,
        SessionRevocationReason reason,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>Grava tudo numa transação; lança <see cref="ConcurrencyConflictException"/>.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
