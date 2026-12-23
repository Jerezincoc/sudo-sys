using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

/// <summary>
/// O Escritório desta instalação (v1: no máximo um, garantido pelo banco). Aponta o usuário e o perfil
/// MASTER e guarda o hash do código de recuperação (PROP-001 D5).
/// </summary>
public sealed class Office
{
    private Office()
    {
    }

    public OfficeId Id { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public UserId MasterUserId { get; private init; }

    /// <summary>Este perfil vale o catálogo inteiro, inclusive permissões criadas depois.</summary>
    public RoleId MasterRoleId { get; private init; }

    public string RecoveryCodeHash { get; private set; } = string.Empty;

    public static Office Create(User master, Role masterRole, string recoveryCodeHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentNullException.ThrowIfNull(masterRole);
        if (masterRole.IsSystem || masterRole.OfficeId != master.OfficeId || master.RoleId != masterRole.Id)
        {
            throw new ArgumentException("The MASTER role must be the office role of the MASTER user.", nameof(masterRole));
        }

        var office = new Office
        {
            Id = master.OfficeId,
            CreatedAt = now.ToUniversalTime(),
            MasterUserId = master.Id,
            MasterRoleId = masterRole.Id
        };
        office.ReplaceRecoveryCode(recoveryCodeHash);
        return office;
    }

    /// <summary>O código anterior deixa de valer.</summary>
    public void ReplaceRecoveryCode(string recoveryCodeHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recoveryCodeHash);
        RecoveryCodeHash = recoveryCodeHash;
    }

    public IReadOnlySet<Permission> PermissionsOf(Role role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return role.Id == MasterRoleId ? PermissionCatalog.All : role.Permissions;
    }
}
