using System.Runtime.InteropServices;
using Npgsql;
using SudoSys.Api.Backup;

namespace SudoSys.Api.Commands;

/// <summary><c>backup &lt;arquivo&gt;</c> e <c>restore &lt;arquivo&gt;</c> (PROP-008).</summary>
public static class BackupCommands
{
    public const string Backup = "backup";
    public const string Restore = "restore";

    /// <summary>A senha que cifra o arquivo; nunca vem de argumento.</summary>
    public const string PasswordVariable = "SUDOSYS_BACKUP_PASSWORD";

    public static async Task<int> RunAsync(IServiceProvider services, string command, string path, string connectionString)
    {
        var password = Environment.GetEnvironmentVariable(PasswordVariable);
        if (string.IsNullOrEmpty(password))
        {
            await Console.Error.WriteLineAsync($"Defina {PasswordVariable} com a senha do backup.");
            return 1;
        }

        // Ctrl+C, SIGTERM e terminal fechado encerram o pg_dump ou o pg_restore e apagam o arquivo incompleto.
        using var cancel = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Stop);

        try
        {
            var tools = PgTools.FromEnvironment();
            var manifest = command == Backup
                ? await DatabaseBackup.CreateAsync(services, connectionString, path, password, tools, cancel.Token)
                : await DatabaseRestore.RunAsync(services, connectionString, path, password, tools, cancel.Token);
            Console.WriteLine(command == Backup
                ? $"Backup gravado e verificado em {Path.GetFullPath(path)}."
                : "Banco restaurado.");
            Console.WriteLine(
                $"Feito em {manifest.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC, versão {manifest.AppVersion}, " +
                $"PostgreSQL {manifest.PostgresVersion}, SHA-256 do dump {manifest.DumpSha256}.");
            if (command == Restore)
            {
                Console.WriteLine("Se esta versão for mais nova que a do backup, rode o comando migrate.");
            }

            return 0;
        }
        catch (Exception failure) when (
            failure is BackupException or NpgsqlException or IOException or UnauthorizedAccessException)
        {
            await Console.Error.WriteLineAsync(failure.Message);
            return 1;
        }
        catch (OperationCanceledException)
        {
            await Console.Error.WriteLineAsync("Interrompido.");
            return 1;
        }

        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = true;
            cancel.Cancel();
        }
    }
}
