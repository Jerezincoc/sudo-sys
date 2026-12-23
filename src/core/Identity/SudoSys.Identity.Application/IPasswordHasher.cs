namespace SudoSys.Identity.Application;

public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Com <paramref name="passwordHash"/> nulo verifica um hash fictício e devolve falso, para que
    /// usuário inexistente ou sem senha custe o mesmo que senha errada.
    /// </summary>
    bool Verify(string? passwordHash, string password);
}
