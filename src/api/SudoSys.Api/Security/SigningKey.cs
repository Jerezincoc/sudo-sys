using System.Security.Cryptography;
using System.Text;

namespace SudoSys.Api.Security;

/// <summary>
/// Chave do access token: vem da variável <see cref="Variable"/> ou de um arquivo gerado no diretório
/// de dados do usuário. Nunca do repositório nem de arquivo de configuração.
/// </summary>
public static class SigningKey
{
    public const string Variable = "SUDOSYS_JWT_KEY";
    public const string FileName = "jwt.key";
    private const int MinimumBytes = 32;

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode Others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    public static string DefaultDirectory()
    {
        var data = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
        return string.IsNullOrEmpty(data)
            ? throw new InvalidOperationException($"No user data directory is available; set {Variable}.")
            : Path.Combine(data, "SudoSys");
    }

    /// <summary>
    /// No Windows o arquivo herda a ACL da pasta: fora do perfil do usuário ela pode deixar outros
    /// lerem a chave, então é recusada.
    /// </summary>
    public static string CustomDirectory(string configured, string userProfile, bool windows)
    {
        var folder = Path.GetFullPath(configured);
        if (!windows)
        {
            return folder;
        }

        var inside = !string.IsNullOrEmpty(userProfile) && folder.StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(userProfile)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
        return inside
            ? folder
            : throw new InvalidOperationException(
                $"SudoSys:DataDirectory must be inside the user profile on Windows; or set {Variable}.");
    }

    /// <summary>Lança se a chave for curta ou o arquivo estiver aberto a outros usuários.</summary>
    public static byte[] Load(string? fromEnvironment, Func<string> directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (fromEnvironment is not null)
        {
            return Validate(fromEnvironment, Variable);
        }

        var folder = directory();
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            Generate(folder, path);
        }

        // No Windows a proteção é a ACL do perfil do usuário.
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & Others) != 0)
        {
            throw new InvalidOperationException($"Key file {path} is accessible to other users; chmod 600 it.");
        }

        return Validate(File.ReadAllText(path).Trim(), path);
    }

    private static byte[] Validate(string key, string source)
    {
        var bytes = Encoding.UTF8.GetBytes(key);
        return bytes.Length >= MinimumBytes
            ? bytes
            : throw new InvalidOperationException($"The signing key from {source} has less than {MinimumBytes} bytes.");
    }

    // Grava num temporário e renomeia: ninguém lê um arquivo pela metade nem troca uma chave existente.
    private static void Generate(string folder, string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, OwnerOnly | UnixFileMode.UserExecute);
            options.UnixCreateMode = OwnerOnly;
        }

        var temporary = Path.Combine(folder, $"{FileName}.{Guid.NewGuid():N}.tmp");
        using (var stream = new FileStream(temporary, options))
        {
            stream.Write(Encoding.ASCII.GetBytes(Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))));
        }

        try
        {
            File.Move(temporary, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            File.Delete(temporary);
        }
    }
}
