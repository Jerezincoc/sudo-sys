using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Api.Backup;

namespace SudoSys.Api.IntegrationTests;

/// <summary>
/// Ida e volta com <c>pg_dump</c> e <c>pg_restore</c> de verdade (OD-005). Eles não podem ser mais antigos que o
/// servidor; fora do PATH, informe a pasta em <c>SUDOSYS_PG_BIN</c>.
/// </summary>
[Collection(PostgreSqlGroup.Name)]
public sealed class BackupRestoreTests(PostgreSql database)
{
    private const string Password = "senha-do-backup-1";

    private static readonly string[] HistoryOnly = ["registry.history.view"];

    private static readonly PgTools Tools = PgTools.FromEnvironment();

    [Fact]
    public async Task ABackupRestoredIntoANewDatabaseHasTheSameRows()
    {
        await using var app = await ApiApp.StartAsync(database);
        await SeedAsync(app);
        using var folder = new TempFolder();
        var target = database.ReserveDatabaseName();

        var written = await BackupAsync(app, folder.File);
        var restored = await RestoreAsync(app, folder.File, target);

        Assert.Equal(written.DumpSha256, restored.DumpSha256);
        Assert.Equal(await FingerprintAsync(app.ConnectionString), await FingerprintAsync(target));
        Assert.All(["identity", "registry", "payroll"], context => Assert.NotEmpty(written.Migrations[context]));
        Assert.Equal([folder.File], Directory.GetFiles(folder.Path));
        // A visão das trilhas e a regra de só inserção também voltam.
        const string trail = "SELECT string_agg(h::text, E'\\n' ORDER BY h::text) FROM registry.history_entries h";
        Assert.Contains("termination", await TextAsync(target, trail), StringComparison.Ordinal);
        Assert.Equal(await TextAsync(app.ConnectionString, trail), await TextAsync(target, trail));
        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => PostgreSql.ExecuteAsync(target, "DELETE FROM registry.record_changes"));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(folder.File));
        }
    }

    [Fact]
    public async Task ADatabaseWithAnythingInItIsNotTouched()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        await BackupAsync(app, folder.File);
        var target = await database.CreateEmptyDatabaseAsync();
        await PostgreSql.ExecuteAsync(target, "CREATE TABLE ja_existe (id int)");

        var error = await Assert.ThrowsAsync<BackupException>(() => RestoreAsync(app, folder.File, target));

        Assert.Contains("vazio", error.Message, StringComparison.Ordinal);
        Assert.Equal("public.ja_existe:0:", await FingerprintAsync(target));
    }

    [Fact]
    public async Task AnEmptyDatabaseIsAccepted()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        await BackupAsync(app, folder.File);
        var target = await database.CreateEmptyDatabaseAsync();

        await RestoreAsync(app, folder.File, target);

        Assert.Equal(await FingerprintAsync(app.ConnectionString), await FingerprintAsync(target));
    }

    [Fact]
    public async Task ADamagedBackupOrWrongPasswordNeverCreatesTheDatabase()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        await BackupAsync(app, folder.File);
        var target = database.ReserveDatabaseName();

        await Assert.ThrowsAsync<BackupException>(
            () => RestoreAsync(app, folder.File, target, password: "outra-senha-qualquer"));
        var bytes = await File.ReadAllBytesAsync(folder.File);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(folder.File, bytes);
        await Assert.ThrowsAsync<BackupException>(() => RestoreAsync(app, folder.File, target));

        var missing = await Assert.ThrowsAsync<PostgresException>(() => FingerprintAsync(target));
        Assert.Equal(PostgresErrorCodes.InvalidCatalogName, missing.SqlState);
    }

    [Fact]
    public async Task AnExistingFileIsNotOverwrittenAndAFailureLeavesNothingBehind()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File, "outro");

        await Assert.ThrowsAsync<BackupException>(() => BackupAsync(app, folder.File));
        var other = Path.Combine(folder.Path, "novo.sudobkp");
        await Assert.ThrowsAsync<BackupException>(() => BackupAsync(app, other, password: "curta"));

        Assert.Equal("outro", await File.ReadAllTextAsync(folder.File));
        Assert.Equal([folder.File], Directory.GetFiles(folder.Path));
    }

    [Fact]
    public async Task APgDumpOlderThanTheServerIsRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // O pg_dump falso é um script de shell.
        }

        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        using var bin = new TempFolder();
        var fake = Path.Combine(bin.Path, "pg_dump");
        await File.WriteAllTextAsync(fake, "#!/bin/sh\necho 'pg_dump (PostgreSQL) 9.6.24'\n");
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var error = await Assert.ThrowsAsync<BackupException>(
            () => BackupAsync(app, folder.File, tools: new PgTools(bin.Path)));

        Assert.Contains("pg_dump 9 é mais antigo que o servidor", error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void ThePasswordGoesOnlyInTheEnvironmentOfTheChild()
    {
        var start = new PgTools(null).StartInfo(
            "pg_dump", "Host=db;Port=5433;Database=d;Username=u;Password=segredo-do-banco;SSL Mode=VerifyFull",
            ["--format=custom"]);

        Assert.Equal("segredo-do-banco", start.Environment["PGPASSWORD"]);
        Assert.Equal(["--format=custom"], start.ArgumentList);
        Assert.Equal(("db", "5433", "d", "u", "verify-full"), (
            start.Environment["PGHOST"], start.Environment["PGPORT"], start.Environment["PGDATABASE"],
            start.Environment["PGUSER"], start.Environment["PGSSLMODE"]));
        Assert.DoesNotContain(start.Environment.Keys, key =>
            key.StartsWith("SUDOSYS_", StringComparison.Ordinal)
            || key.StartsWith("ConnectionStrings", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReadFailureOfTheBackupIsNotMistakenForPgRestoreLeaving()
    {
        var (file, manifest) = await SmallBackupAsync();
        using var broken = new FailingStream(file.ToArray()[..BackupCipher.HeaderSize], failWrites: false);

        await Assert.ThrowsAsync<IOException>(
            () => DatabaseRestore.FeedAsync(broken, Password, manifest, new MemoryStream()));
    }

    [Fact]
    public async Task PgRestoreLeavingBeforeReadingEverythingIsLeftToItsExitCode()
    {
        var (file, manifest) = await SmallBackupAsync();
        using var closed = new FailingStream([], failWrites: true);

        await DatabaseRestore.FeedAsync(file, Password, manifest, closed);
    }

    [Fact]
    public void VerifyFullWithoutARootCertificateTrustsTheSystemStore()
    {
        var start = new PgTools(null).StartInfo("pg_dump", "Host=db;Database=d;SSL Mode=VerifyFull", []);

        Assert.Equal("system", start.Environment["PGSSLROOTCERT"]);
    }

    [Fact]
    public void VerifyCaWithoutARootCertificateIsRefusedClearly()
    {
        var error = Assert.Throws<BackupException>(
            () => new PgTools(null).StartInfo("pg_dump", "Host=db;Database=d;SSL Mode=VerifyCA", []));

        Assert.Contains("Root Certificate", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheToolsSpeakEnglishSoTheirErrorsAreFound()
    {
        var start = new PgTools(null).StartInfo("pg_dump", "Host=db;Database=d", []);

        Assert.Equal("C", start.Environment["LC_ALL"]);
        Assert.False(start.Environment.ContainsKey("LANGUAGE"));
    }

    [Fact]
    public async Task AConnectionWithoutADatabaseIsRefusedBeforeAnything()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        var nameless = new NpgsqlConnectionStringBuilder(app.ConnectionString) { Database = null }.ConnectionString;

        var backup = await Assert.ThrowsAsync<BackupException>(
            () => DatabaseBackup.CreateAsync(app.Services, nameless, folder.File, Password, Tools));
        var restore = await Assert.ThrowsAsync<BackupException>(
            () => RestoreAsync(app, folder.File, nameless));

        Assert.Contains("Database", backup.Message, StringComparison.Ordinal);
        Assert.Contains("Database", restore.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public async Task AnEmptyDatabaseCanBeBackedUpAndRestored()
    {
        await using var app = await ApiApp.StartAsync(database);
        var empty = await database.CreateEmptyDatabaseAsync();
        using var folder = new TempFolder();

        var manifest = await DatabaseBackup.CreateAsync(app.Services, empty, folder.File, Password, Tools);
        await RestoreAsync(app, folder.File, database.ReserveDatabaseName());

        Assert.All(manifest.Migrations.Values, Assert.Empty);
    }

    [Fact]
    public async Task ADatabaseMissingAModuleIsBackedUpBeforeTheMigrate()
    {
        // Como um banco de uma versão anterior à que criou o módulo, antes do migrate.
        await using var app = await ApiApp.StartAsync(database);
        await PostgreSql.ExecuteAsync(app.ConnectionString, "DROP SCHEMA payroll CASCADE");
        using var folder = new TempFolder();
        var target = database.ReserveDatabaseName();

        var manifest = await BackupAsync(app, folder.File);
        await RestoreAsync(app, folder.File, target);

        Assert.Empty(manifest.Migrations["payroll"]);
        Assert.NotEmpty(manifest.Migrations["identity"]);
        Assert.NotEmpty(manifest.Migrations["registry"]);
        Assert.Equal(await FingerprintAsync(app.ConnectionString), await FingerprintAsync(target));
    }

    [Fact]
    public async Task ALeftoverPartialFileIsExplainedAndKept()
    {
        await using var app = await ApiApp.StartAsync(database);
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File + ".partial", "sobra");

        var error = await Assert.ThrowsAsync<BackupException>(() => BackupAsync(app, folder.File));

        Assert.Contains(".partial", error.Message, StringComparison.Ordinal);
        Assert.Contains("apague", error.Message, StringComparison.Ordinal);
        Assert.Equal("sobra", await File.ReadAllTextAsync(folder.File + ".partial"));
    }

    [Fact]
    public async Task ATerminatedBackupRemovesItsPartialFile()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // SIGTERM e o pg_dump falso são de Unix.
        }

        var connectionString = await database.CreateEmptyDatabaseAsync();
        using var folder = new TempFolder();
        using var bin = new TempFolder();
        var fake = Path.Combine(bin.Path, "pg_dump");
        await File.WriteAllTextAsync(
            fake,
            "#!/bin/sh\n[ \"$1\" = --version ] && echo 'pg_dump (PostgreSQL) 99.0' && exit 0\nexec sleep 60\n");
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var start = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, "backup", folder.File])
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        start.Environment["ConnectionStrings__SudoSys"] = connectionString;
        start.Environment["SUDOSYS_BACKUP_PASSWORD"] = Password;
        start.Environment["SUDOSYS_PG_BIN"] = bin.Path;
        using var api = Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            while (!File.Exists(folder.File + ".partial"))
            {
                Assert.False(api.HasExited);
                await Task.Delay(50, limit.Token);
            }

            using var kill = Process.Start("kill", ["-TERM", api.Id.ToString(CultureInfo.InvariantCulture)]);
            await api.WaitForExitAsync(limit.Token);
        }
        finally
        {
            if (!api.HasExited)
            {
                api.Kill(entireProcessTree: true);
            }
        }

        Assert.Empty(Directory.GetFiles(folder.Path));
        Assert.Equal(1, api.ExitCode);
        Assert.Contains("Interrompido", await api.StandardError.ReadToEndAsync(), StringComparison.Ordinal);
    }

    private static async Task<(MemoryStream File, BackupManifest Manifest)> SmallBackupAsync()
    {
        var file = new MemoryStream();
        var manifest = await BackupArchive.WriteAsync(
            file, Password, new MemoryStream(new byte[100]), BackupArchiveTests.Manifest());
        file.Position = 0;
        return (file, manifest);
    }

    /// <summary>Lê o que recebeu e depois falha como um disco; ou falha na escrita como um pipe fechado.</summary>
    private sealed class FailingStream(byte[] readable, bool failWrites) : MemoryStream(readable)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < Length
                ? base.ReadAsync(buffer, cancellationToken)
                : throw new IOException("leitura");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            failWrites ? throw new IOException("pipe") : ValueTask.CompletedTask;
    }

    private static async Task SeedAsync(ApiApp app)
    {
        var browser = await app.SignedInAsync();
        using var company = await browser.PostAsync(
            "/companies", new { legalName = "Empresa Fictícia ção", cnpj = "12.ABC.345/01DE-35" });
        company.EnsureSuccessStatusCode();
        using var employee = await browser.PostAsync("/employees", new
        {
            companyId = (await Browser.JsonAsync(company)).GetProperty("id").GetGuid(),
            name = "Pessoa de Teste",
            cpf = "123.456.789-09",
            admissionDate = "2026-03-02",
            baseSalary = 2500.50m,
            jobTitle = "Auxiliar"
        });
        employee.EnsureSuccessStatusCode();
        var hired = await Browser.JsonAsync(employee);
        var companyId = hired.GetProperty("companyId").GetGuid();
        using var termination = await browser.PutAsync($"/employees/{hired.GetProperty("id").GetGuid()}/termination", new
        {
            terminationDate = "2026-08-14",
            reason = "Pedido",
            version = hired.GetProperty("version").GetString()
        });
        termination.EnsureSuccessStatusCode();
        using var import = await browser.PostCsvAsync(
            $"/companies/{companyId}/employee-imports",
            "nome;cpf;admissao;salario;cargo\nAna Fictícia;01234567890;05/03/2026;1000;Auxiliar\n");
        import.EnsureSuccessStatusCode();
        using var role = await browser.PostAsync(
            "/roles", new { name = "Consulta", permissions = HistoryOnly });
        role.EnsureSuccessStatusCode();
        using var run = await browser.PostAsync(
            "/payroll/runs", new { companyId, competence = "03/2026", paymentMonth = "03/2026" });
        run.EnsureSuccessStatusCode();
    }

    private static async Task<BackupManifest> BackupAsync(
        ApiApp app, string file, string password = Password, PgTools? tools = null) =>
        await DatabaseBackup.CreateAsync(app.Services, app.ConnectionString, file, password, tools ?? Tools);

    private static Task<BackupManifest> RestoreAsync(
        ApiApp app, string file, string target, string password = Password) =>
        DatabaseRestore.RunAsync(app.Services, target, file, password, Tools);

    private static async Task<string> TextAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Uma linha por tabela com a contagem e o resumo das linhas.</summary>
    private static async Task<string> FingerprintAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            """
            SELECT format('%I.%I', schemaname, tablename) FROM pg_tables
            WHERE schemaname NOT IN ('pg_catalog', 'information_schema') ORDER BY 1
            """, connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var lines = new List<string>();
        foreach (var table in tables)
        {
            await using var command = new NpgsqlCommand(
                $"SELECT count(*) || ':' || coalesce(md5(string_agg(t::text, ',' ORDER BY t::text)), '') FROM {table} t",
                connection);
            lines.Add($"{table}:{await command.ExecuteScalarAsync()}");
        }

        return string.Join('\n', lines);
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("sudosys-backup-").FullName;

        public string File => System.IO.Path.Combine(Path, "copia.sudobkp");

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
