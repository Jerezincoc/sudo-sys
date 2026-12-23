using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>Quem está pedindo, lido do banco no momento do pedido.</summary>
public sealed record AccessContext(
    OfficeId OfficeId,
    UserId UserId,
    SessionId SessionId,
    string UserName,
    string DisplayName,
    IReadOnlySet<Permission> Permissions,
    CompanyScope CompanyScope);

public sealed class AccessService(
    IOfficeDirectory directory,
    IAuthenticationStoreFactory stores,
    TimeProvider time)
{
    /// <summary>Nulo nega: sessão revogada ou expirada, usuário inelegível ou dado que não confere.</summary>
    public async Task<AccessContext?> ResolveAsync(
        OfficeId officeId, UserId userId, SessionId sessionId, CancellationToken cancellationToken)
    {
        if (await directory.FindOfficeIdAsync(cancellationToken) != officeId)
        {
            return null;
        }

        await using var store = stores.Open(officeId);
        var session = await store.FindSessionAsync(sessionId, cancellationToken);
        if (session is null || session.UserId != userId || !session.IsActive(time.GetUtcNow()))
        {
            return null;
        }

        // O bloqueio por falhas não derruba sessão aberta, como no refresh.
        var user = await store.FindUserAsync(userId, cancellationToken);
        if (user is null || user.Status == UserStatus.Deactivated || user.MustChangePassword)
        {
            return null;
        }

        var office = await store.FindOfficeAsync(cancellationToken);
        var role = await store.FindRoleAsync(user.RoleId, cancellationToken);
        return office is null || role is null
            ? null
            : new AccessContext(
                officeId, userId, sessionId, user.UserName, user.DisplayName,
                office.PermissionsOf(role), user.CompanyScope);
    }

    /// <summary>
    /// Traduz o login digitado. Login desconhecido vira um id que não existe, para que a autenticação
    /// faça o mesmo trabalho e registre a falha. Nulo só sem escritório.
    /// </summary>
    public async Task<(OfficeId Office, UserId User)?> FindLoginAsync(
        string userName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userName);
        if (await directory.FindOfficeIdAsync(cancellationToken) is not { } officeId)
        {
            return null;
        }

        await using var store = stores.Open(officeId);
        var user = await store.FindUserByNameAsync(userName.ToLowerInvariant(), cancellationToken);
        return (officeId, user?.Id ?? UserId.New());
    }
}
