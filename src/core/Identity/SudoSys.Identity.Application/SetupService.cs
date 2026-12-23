using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>Classe e não record para o código nunca aparecer em <c>ToString</c>.</summary>
public sealed class SetupOutcome(OfficeId officeId, UserId userId, string recoveryCode)
{
    public OfficeId OfficeId { get; } = officeId;

    public UserId UserId { get; } = userId;

    /// <summary>Só existe aqui: o banco guarda apenas o hash.</summary>
    public string RecoveryCode { get; } = recoveryCode;
}

/// <summary>Primeiro acesso da instalação: Escritório, perfil MASTER e usuário MASTER, de uma vez.</summary>
public sealed class SetupService(
    IOfficeDirectory directory,
    IAuthenticationStoreFactory stores,
    IPasswordHasher hasher,
    TimeProvider time,
    AuthenticationOptions options)
{
    public const string MasterRoleName = "MASTER";

    private static readonly Error AlreadyDone = new("setup.already_done", "This installation is already set up.");

    public async Task<bool> IsSetUpAsync(CancellationToken cancellationToken) =>
        await directory.FindOfficeIdAsync(cancellationToken) is not null;

    public async Task<Result<SetupOutcome>> SetUpAsync(
        string userName,
        string displayName,
        string password,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        if (await IsSetUpAsync(cancellationToken))
        {
            return Result.Failure<SetupOutcome>(AlreadyDone);
        }

        if (PasswordRules.Check(password, options) is { } invalid)
        {
            return Result.Failure<SetupOutcome>(invalid);
        }

        var officeId = OfficeId.New();
        var role = Role.CreateCustom(officeId, MasterRoleName, PermissionCatalog.All).Value;
        var created = User.Create(officeId, userName, displayName, role, CompanyScope.All());
        if (created.IsFailure)
        {
            return Result.Failure<SetupOutcome>(created.Error);
        }

        var user = created.Value;
        // A pessoa escolheu a própria senha agora: não há troca obrigatória.
        var changed = user.ChangePassword(hasher.Hash(password));
        if (changed.IsFailure)
        {
            return Result.Failure<SetupOutcome>(changed.Error);
        }

        var now = time.GetUtcNow();
        var code = RecoveryCode.New();
        await using var store = stores.Open(officeId);
        store.Add(role);
        store.Add(user);
        store.Add(Office.Create(user, role, RecoveryCode.Hash(code), now));
        store.Add(AccessEvent.Record(officeId, now, AccessEventType.OfficeSetUp, correlationId, user.Id, user.Id));
        store.Add(AccessEvent.Record(
            officeId, now, AccessEventType.RecoveryCodeIssued, correlationId, user.Id, user.Id));
        return await store.TrySaveFirstAccessAsync(cancellationToken)
            ? Result.Success(new SetupOutcome(officeId, user.Id, code))
            : Result.Failure<SetupOutcome>(AlreadyDone);
    }
}
