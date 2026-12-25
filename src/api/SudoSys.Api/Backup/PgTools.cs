using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Npgsql;

namespace SudoSys.Api.Backup;

/// <summary>Chama <c>pg_dump</c> e <c>pg_restore</c>. A conexão, com a senha, vai só no ambiente do processo filho.</summary>
public sealed partial class PgTools(string? binDirectory)
{
    public const string BinVariable = "SUDOSYS_PG_BIN";

    public static PgTools FromEnvironment() => new(Environment.GetEnvironmentVariable(BinVariable));

    /// <summary>Sem banco na conexão, a libpq usaria um com o nome do usuário.</summary>
    public static void RequireDatabase(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(new NpgsqlConnectionStringBuilder(connectionString).Database))
        {
            throw new BackupException("A conexão não informa o banco. Inclua Database=... em ConnectionStrings__SudoSys.");
        }
    }

    public ProcessStartInfo StartInfo(string tool, string connectionString, IEnumerable<string> arguments)
    {
        var start = Bare(tool, arguments);
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        Set("PGHOST", connection.Host);
        Set("PGPORT", connection.Port.ToString(CultureInfo.InvariantCulture));
        Set("PGDATABASE", connection.Database);
        Set("PGUSER", connection.Username);
        // Sem senha na conexão, valem PGPASSWORD ou o pgpass de quem chamou.
        Set("PGPASSWORD", connection.Password);
        Set("PGPASSFILE", connection.Passfile);
        Set("PGSSLMODE", connection.SslMode switch
        {
            SslMode.VerifyCA => "verify-ca",
            SslMode.VerifyFull => "verify-full",
            var mode => mode.ToString().ToLowerInvariant()
        });
        Set("PGSSLROOTCERT", connection.RootCertificate);
        Set("PGSSLCERT", connection.SslCertificate);
        Set("PGSSLKEY", connection.SslKey);
        TrustWithoutRootCertificate(start, connection);
        return start;

        void Set(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                start.Environment[name] = value;
            }
        }
    }

    /// <summary>
    /// Sem certificado raiz informado, o Npgsql confia no repositório do sistema e a libpq não: ela procura o
    /// arquivo padrão e falha. <c>system</c> (libpq 16+) faz o mesmo que o Npgsql, mas só vale com verify-full.
    /// </summary>
    private static void TrustWithoutRootCertificate(ProcessStartInfo start, NpgsqlConnectionStringBuilder connection)
    {
        var defaultFile = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "postgresql", "root.crt")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".postgresql", "root.crt");
        if (connection.SslMode is not (SslMode.VerifyCA or SslMode.VerifyFull)
            || start.Environment.ContainsKey("PGSSLROOTCERT") || File.Exists(defaultFile))
        {
            return;
        }

        start.Environment["PGSSLROOTCERT"] = connection.SslMode == SslMode.VerifyFull
            ? "system"
            : throw new BackupException(
                "SSL Mode=VerifyCA precisa do certificado da autoridade: informe Root Certificate=<arquivo> na " +
                "conexão, ou use SSL Mode=VerifyFull com um certificado reconhecido pelo sistema.");
    }

    public async Task<int> MajorVersionAsync(string tool, CancellationToken token = default)
    {
        using var process = Start(Bare(tool, ["--version"]));
        var output = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        var version = VersionPattern().Match(output);
        return process.ExitCode == 0 && version.Success
            ? int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture)
            : throw new BackupException($"Não foi possível ler a versão do {tool}.");
    }

    public static Process Start(ProcessStartInfo start)
    {
        try
        {
            return Process.Start(start)!;
        }
        catch (Win32Exception)
        {
            throw new BackupException(
                $"Não foi possível executar {Path.GetFileName(start.FileName)}. Instale as ferramentas de cliente do " +
                $"PostgreSQL ou informe a pasta delas em {BinVariable}.");
        }
    }

    /// <summary>As primeiras linhas de erro, sem DETAIL e CONTEXT, que podem trazer dados de pessoas.</summary>
    public static string Errors(string standardError) => string.Join(
        Environment.NewLine,
        standardError.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("pg_", StringComparison.Ordinal) && line.Contains("error", StringComparison.Ordinal))
            .Take(5));

    private ProcessStartInfo Bare(string tool, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(
            string.IsNullOrWhiteSpace(binDirectory) ? tool : Path.Combine(binDirectory, tool), arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        // Nada herdado pode mudar o alvo, e o filho não precisa dos segredos da aplicação.
        foreach (var name in start.Environment.Keys.Where(IsNotForTheChild).ToList())
        {
            start.Environment.Remove(name);
        }

        // Ferramentas traduzidas escrevem "erro:", que Errors não reconheceria.
        start.Environment["LC_ALL"] = "C";
        start.Environment.Remove("LANGUAGE");

        return start;
    }

    private static bool IsNotForTheChild(string name) =>
        name is "PGHOSTADDR" or "PGSERVICE" or "PGSERVICEFILE" or "PGOPTIONS"
        || name.StartsWith("SUDOSYS_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("ConnectionStrings", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\(PostgreSQL\) (\d+)")]
    private static partial Regex VersionPattern();
}
