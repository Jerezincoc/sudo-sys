using System.Data;
using System.Reflection;
using Npgsql;

namespace SudoSys.Api.Backup;

public static class DatabaseBackup
{
    /// <summary>
    /// Grava o backup cifrado em <paramref name="path"/>, que não pode existir. O arquivo só aparece com esse nome
    /// depois de relido e verificado (OD-005).
    /// </summary>
    public static async Task<BackupManifest> CreateAsync(
        IServiceProvider services, string connectionString, string path, string password, PgTools tools,
        CancellationToken token = default)
    {
        PgTools.RequireDatabase(connectionString);
        if (File.Exists(path))
        {
            throw new BackupException($"O arquivo {path} já existe. Informe outro nome.");
        }

        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(token);
        var server = connection.PostgreSqlVersion;
        var client = await tools.MajorVersionAsync("pg_dump", token);
        if (client < server.Major)
        {
            throw new BackupException(
                $"O pg_dump {client} é mais antigo que o servidor PostgreSQL {server.Major}. Instale o pg_dump " +
                $"{server.Major} ou mais novo, ou informe a pasta dele em {PgTools.BinVariable}.");
        }

        // As migrations do manifesto e o dump saem da mesma fotografia do banco.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        string snapshot;
        await using (var export = new NpgsqlCommand("SELECT pg_export_snapshot()", connection, transaction))
        {
            snapshot = (string)(await export.ExecuteScalarAsync(token))!;
        }

        var manifest = new BackupManifest(
            BackupManifest.CurrentVersion, DateTimeOffset.UtcNow,
            typeof(DatabaseBackup).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion,
            server.ToString(), client.ToString(System.Globalization.CultureInfo.InvariantCulture),
            await ApplicationSchema.AppliedAsync(services, connection, transaction, token), 0, string.Empty);

        var partial = path + ".partial";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        // Fora do try: um .partial que já exista é de outra execução e não é apagado.
        FileStream file;
        try
        {
            file = new FileStream(partial, options);
        }
        catch (IOException) when (File.Exists(partial))
        {
            throw new BackupException(
                $"Já existe {partial}, de um backup em andamento ou interrompido. Se nenhum outro backup estiver " +
                "rodando, apague esse arquivo e tente de novo.");
        }

        try
        {
            await using (file)
            {
                manifest = await DumpAsync(file, password, connectionString, snapshot, tools, manifest, token);
                file.Flush(flushToDisk: true);
                file.Position = 0;
                await BackupArchive.VerifyAsync(file, password, token);
            }

            File.Move(partial, path, overwrite: false);
            return manifest;
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private static async Task<BackupManifest> DumpAsync(
        Stream file, string password, string connectionString, string snapshot, PgTools tools,
        BackupManifest manifest, CancellationToken token)
    {
        using var process = PgTools.Start(tools.StartInfo(
            "pg_dump", connectionString,
            ["--format=custom", "--no-owner", "--no-privileges", "--no-password", $"--snapshot={snapshot}"]));
        try
        {
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync(token);
            var written = await BackupArchive.WriteAsync(
                file, password, process.StandardOutput.BaseStream, manifest, token);
            await process.WaitForExitAsync(token);
            return process.ExitCode == 0
                ? written
                : throw new BackupException($"O pg_dump falhou.{Environment.NewLine}{PgTools.Errors(await errors)}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
