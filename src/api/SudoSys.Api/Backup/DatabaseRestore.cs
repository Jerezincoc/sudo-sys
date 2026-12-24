using System.Globalization;
using Npgsql;

namespace SudoSys.Api.Backup;

public static class DatabaseRestore
{
    /// <summary>
    /// Restaura em um banco novo (criado aqui) ou vazio. O arquivo inteiro é verificado antes de o banco ser
    /// tocado, e o <c>pg_restore</c> roda em uma transação: ou entra tudo ou nada.
    /// </summary>
    public static async Task<BackupManifest> RunAsync(
        IServiceProvider services, string connectionString, string path, string password, PgTools tools,
        CancellationToken token = default)
    {
        PgTools.RequireDatabase(connectionString);
        await using var file = File.Exists(path)
            ? File.OpenRead(path)
            : throw new BackupException($"Arquivo {path} não encontrado.");
        var manifest = await BackupArchive.VerifyAsync(file, password, token);
        RefuseUnknownMigrations(manifest, ApplicationSchema.Known(services));

        var client = await tools.MajorVersionAsync("pg_restore", token);
        var dumpedBy = int.Parse(manifest.PgDumpVersion, CultureInfo.InvariantCulture);
        if (client < dumpedBy)
        {
            throw new BackupException(
                $"O pg_restore {client} é mais antigo que o pg_dump {dumpedBy} que fez o backup. Instale o " +
                $"{dumpedBy} ou mais novo, ou informe a pasta dele em {PgTools.BinVariable}.");
        }

        var target = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        await CreateIfMissingAsync(target, token);
        await using var connection = new NpgsqlConnection(target.ConnectionString);
        await connection.OpenAsync(token);
        var source = Version.Parse(manifest.PostgresVersion).Major;
        if (connection.PostgreSqlVersion.Major < source)
        {
            throw new BackupException(
                $"O backup é do PostgreSQL {source} e o servidor é o {connection.PostgreSqlVersion.Major}, mais antigo.");
        }

        await RefuseUnlessEmptyAsync(connection, token);
        file.Position = 0;
        await RestoreDumpAsync(file, password, manifest, connectionString, target.Database!, tools, token);

        var applied = await ApplicationSchema.AppliedAsync(services, connection, null, token);
        if (manifest.Migrations.Any(module => !applied[module.Key].SequenceEqual(module.Value)))
        {
            throw new BackupException("As migrations do banco restaurado não conferem com o manifesto.");
        }

        return manifest;
    }

    public static void RefuseUnknownMigrations(
        BackupManifest manifest, IReadOnlyDictionary<string, IReadOnlyList<string>> known)
    {
        if (manifest.Migrations.Any(module =>
            !known.TryGetValue(module.Key, out var ids) || module.Value.Except(ids).Any()))
        {
            throw new BackupException(
                "O backup tem migrations que esta versão não conhece. Restaure com uma versão igual ou mais nova " +
                "que a que o fez.");
        }
    }

    public static async Task FeedAsync(
        Stream backup, string password, BackupManifest verified, Stream pipe, CancellationToken token = default)
    {
        var target = new PipeWriter(pipe);
        try
        {
            await BackupArchive.CopyDumpAsync(backup, password, verified, target, token);
        }
        catch (IOException) when (target.Broken)
        {
            // O pg_restore saiu antes de ler tudo; o motivo está no código de saída e no stderr.
        }
    }

    /// <summary>Marca a falha de escrita no pipe, para não confundi-la com falha ao ler o backup.</summary>
    private sealed class PipeWriter(Stream pipe) : Stream
    {
        public bool Broken { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                await pipe.WriteAsync(buffer, cancellationToken);
            }
            catch (IOException)
            {
                Broken = true;
                throw;
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static async Task CreateIfMissingAsync(NpgsqlConnectionStringBuilder target, CancellationToken token)
    {
        try
        {
            await using var probe = new NpgsqlConnection(target.ConnectionString);
            await probe.OpenAsync(token);
        }
        catch (PostgresException missing) when (missing.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            await using var admin = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync(token);
            using var quoting = new NpgsqlCommandBuilder();
            await using var create = new NpgsqlCommand(
                $"CREATE DATABASE {quoting.QuoteIdentifier(target.Database!)} TEMPLATE template0", admin);
            await create.ExecuteNonQueryAsync(token);
        }
    }

    private static async Task RefuseUnlessEmptyAsync(NpgsqlConnection connection, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT FROM pg_namespace
                WHERE nspname NOT LIKE 'pg\_%' AND nspname NOT IN ('public', 'information_schema')
                UNION ALL SELECT FROM pg_class WHERE relnamespace = 'public'::regnamespace
                UNION ALL SELECT FROM pg_proc WHERE pronamespace = 'public'::regnamespace
                UNION ALL SELECT FROM pg_type WHERE typnamespace = 'public'::regnamespace
                UNION ALL SELECT FROM pg_largeobject_metadata)
            """, connection);
        if ((bool)(await command.ExecuteScalarAsync(token))!)
        {
            throw new BackupException(
                $"O banco {connection.Database} não está vazio. A restauração só grava em um banco novo ou vazio.");
        }
    }

    private static async Task RestoreDumpAsync(
        Stream file, string password, BackupManifest manifest, string connectionString, string databaseName,
        PgTools tools, CancellationToken token)
    {
        // Entre aspas, como conninfo: um nome com "=" não vira parâmetro de conexão.
        var quoted = databaseName.Replace("\\", "\\\\").Replace("'", "\\'");
        using var process = PgTools.Start(tools.StartInfo(
            "pg_restore", connectionString,
            [
                "--single-transaction", "--exit-on-error", "--no-owner", "--no-privileges", "--no-password",
                $"--dbname=dbname='{quoted}'"
            ]));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            await FeedAsync(file, password, manifest, process.StandardInput.BaseStream, token);
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Pipe já fechado do outro lado.
            }

            await process.WaitForExitAsync(token);
            await output;
            if (process.ExitCode != 0)
            {
                throw new BackupException(
                    $"O pg_restore falhou e nada foi gravado.{Environment.NewLine}{PgTools.Errors(await errors)}");
            }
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
