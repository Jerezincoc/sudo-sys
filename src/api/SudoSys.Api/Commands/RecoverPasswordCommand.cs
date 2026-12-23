using System.Text;
using SudoSys.Identity.Application;

namespace SudoSys.Api.Commands;

/// <summary>Redefine a senha do MASTER com o código de recuperação, só pela máquina do banco.</summary>
public static class RecoverPasswordCommand
{
    public const string Name = "recover-password";

    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        // Lidos do console, nunca de argumentos, que ficam no histórico e na lista de processos.
        var code = Ask("Código de recuperação: ");
        var password = Ask("Nova senha: ");
        if (password != Ask("Repita a nova senha: "))
        {
            await Console.Error.WriteLineAsync("As senhas não conferem. Nada foi alterado.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<RecoveryService>()
            .RecoverMasterPasswordAsync(code, password, Guid.CreateVersion7(), cancellationToken);
        if (result.IsFailure)
        {
            await Console.Error.WriteLineAsync(result.Error.Code == "recovery.denied"
                ? "Recuperação recusada. Nada foi alterado."
                : result.Error.Message);
            return 1;
        }

        Console.WriteLine($"Senha de \"{result.Value.UserName}\" redefinida e sessões encerradas.");
        Console.WriteLine("O código usado não vale mais. Guarde o novo, que não será mostrado de novo:");
        Console.WriteLine(result.Value.NewRecoveryCode);
        return 0;
    }

    private static string Ask(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var typed = new StringBuilder();
        for (var key = Console.ReadKey(intercept: true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(intercept: true))
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }

        Console.WriteLine();
        return typed.ToString();
    }
}
