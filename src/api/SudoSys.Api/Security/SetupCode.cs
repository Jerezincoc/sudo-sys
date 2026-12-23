using System.Security.Cryptography;
using System.Text;
using SudoSys.Identity.Application;

namespace SudoSys.Api.Security;

/// <summary>
/// Código de primeiro acesso: só quem vê o console da API o conhece. Um pedido que um proxy local faça
/// parecer da própria máquina não basta para criar o escritório. Vive só na memória do processo.
/// </summary>
public sealed class SetupCode
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private volatile bool _used;

    public string Value { get; } = string.Join(
        '-', Enumerable.Range(0, 5).Select(_ => RandomNumberGenerator.GetString(Alphabet, 4)));

    public bool Matches(string? candidate) => CryptographicOperations.FixedTimeEquals(
        Hash(candidate ?? string.Empty), Hash(Value)) && !_used;

    public void Consume() => _used = true;

    public void Announce(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.WriteLine($"Primeiro acesso: informe o código {Value} (vale uma vez, até a API reiniciar).");
    }

    /// <summary>Imprime o código, salvo quando se sabe que o escritório já existe.</summary>
    public static async Task AnnounceIfNeededAsync(IServiceProvider services, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        try
        {
            if (await scope.ServiceProvider.GetRequiredService<SetupService>().IsSetUpAsync(CancellationToken.None))
            {
                return;
            }
        }
        catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
        {
            // Banco fora do ar ou sem migrations: imprimir a mais não abre nada.
        }

        services.GetRequiredService<SetupCode>().Announce(output);
    }

    // Comparar os hashes dá tempo constante também para tamanhos diferentes.
    private static byte[] Hash(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(new string(code
        .Where(character => character != '-' && !char.IsWhiteSpace(character))
        .Select(char.ToUpperInvariant)
        .ToArray())));
}
