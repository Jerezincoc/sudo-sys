namespace SudoSys.Api.Backup;

/// <summary>O que o backup contém (OD-005). Viaja cifrado, depois do dump.</summary>
public sealed record BackupManifest(
    int Version,
    DateTimeOffset CreatedAtUtc,
    string AppVersion,
    string PostgresVersion,
    string PgDumpVersion,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Migrations,
    long DumpLength,
    string DumpSha256)
{
    public const int CurrentVersion = 1;
}
