namespace SudoSys.Api.Backup;

/// <summary>Falha esperada do backup ou da restauração; a mensagem é para quem opera e não tem segredo.</summary>
public sealed class BackupException(string message) : Exception(message);
