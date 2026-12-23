using SudoSys.Identity.Domain;

namespace SudoSys.Identity.Application;

/// <summary>Durações e limites; os padrões são os de OD-003.</summary>
public sealed record AuthenticationOptions
{
    private readonly TimeSpan _refreshIdleTimeout = TimeSpan.FromHours(8);
    private readonly TimeSpan _sessionAbsoluteLifetime = TimeSpan.FromDays(30);
    private readonly int _minimumPasswordLength = 12;

    public TimeSpan RefreshIdleTimeout
    {
        get => _refreshIdleTimeout;
        init => _refreshIdleTimeout = Positive(value);
    }

    public TimeSpan SessionAbsoluteLifetime
    {
        get => _sessionAbsoluteLifetime;
        init => _sessionAbsoluteLifetime = Positive(value);
    }

    /// <summary>Teto para que uma senha enorme não vire custo de hash.</summary>
    public int MaximumPasswordLength { get; init; } = 1024;

    public LockoutPolicy Lockout { get; init; } = new();

    /// <summary>PROVISÓRIO (PROP-003): só tamanho mínimo, sem regra de composição.</summary>
    public int MinimumPasswordLength
    {
        get => _minimumPasswordLength;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _minimumPasswordLength = value;
        }
    }

    private static TimeSpan Positive(TimeSpan value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
        return value;
    }
}
