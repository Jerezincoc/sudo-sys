namespace SudoSys.Identity.Application;

/// <summary>
/// Outro processo alterou o mesmo registro depois da leitura. Nada foi gravado: quem chamou deve
/// reler os agregados e reaplicar a operação.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
