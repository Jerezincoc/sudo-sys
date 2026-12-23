using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>Classe e não record para o código nunca aparecer em <c>ToString</c>.</summary>
public sealed class RecoveryOutcome(string userName, string newRecoveryCode)
{
    public string UserName { get; } = userName;

    public string NewRecoveryCode { get; } = newRecoveryCode;
}

/// <summary>
/// Redefine a senha do MASTER com o código de recuperação (PROP-001 D5). O uso invalida o código,
/// emite outro, revoga as sessões e é auditado. Só a linha de comando chama.
/// </summary>
public sealed class RecoveryService(
    IOfficeDirectory directory,
    IAuthenticationStoreFactory stores,
    IPasswordHasher hasher,
    TimeProvider time,
    AuthenticationOptions options)
{
    private static readonly Error Denied = new("recovery.denied", "Recovery was denied.");

    public async Task<Result<RecoveryOutcome>> RecoverMasterPasswordAsync(
        string recoveryCode,
        string newPassword,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        if (PasswordRules.Check(newPassword, options) is { } invalid)
        {
            return Result.Failure<RecoveryOutcome>(invalid);
        }

        var denied = Result.Failure<RecoveryOutcome>(Denied);
        if (await directory.FindOfficeIdAsync(cancellationToken) is not { } officeId)
        {
            return denied;
        }

        await using var store = stores.Open(officeId);
        var office = await store.FindOfficeAsync(cancellationToken);
        if (office is null)
        {
            return denied;
        }

        var now = time.GetUtcNow();
        var user = await store.FindUserAsync(office.MasterUserId, cancellationToken);
        var code = RecoveryCode.New();
        var allowed = RecoveryCode.Matches(recoveryCode, office.RecoveryCodeHash)
            && user is not null
            && user.Status != UserStatus.Deactivated;
        if (allowed)
        {
            // O bloqueio por tentativas não pode impedir a recuperação.
            _ = user!.RegisterSuccessfulLogin(now).IsSuccess || user.Unlock().IsSuccess;
            allowed = user.ChangePassword(hasher.Hash(newPassword)).IsSuccess;
        }

        if (!allowed)
        {
            store.Add(AccessEvent.Record(
                officeId, now, AccessEventType.PasswordRecoveryFailed, correlationId, user?.Id));
            await store.SaveChangesAsync(cancellationToken);
            return denied;
        }

        office.ReplaceRecoveryCode(RecoveryCode.Hash(code));
        store.Add(AccessEvent.Record(
            officeId, now, AccessEventType.PasswordRecovered, correlationId, user!.Id));
        store.Add(AccessEvent.Record(
            officeId, now, AccessEventType.RecoveryCodeIssued, correlationId, user.Id));
        try
        {
            await store.SaveRevokingSessionsAsync(
                user.Id, SessionRevocationReason.PasswordRecovered, now, cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Outro uso do mesmo código venceu.
            return denied;
        }

        return Result.Success(new RecoveryOutcome(user.UserName, code));
    }
}
