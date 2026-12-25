namespace SudoSys.Registry.Domain;

/// <summary>
/// Motivos de afastamento da Tabela 18 do eSocial (S-1.3) mais comuns num escritório; os demais entram quando
/// forem pedidos. Os nomes exibidos ficam na tela.
/// </summary>
public static class LeaveReasons
{
    public const string Vacation = "15";

    public static IReadOnlyList<string> All { get; } =
        ["01", "03", "06", "11", "15", "16", "17", "18", "19", "20", "21", "24", "25", "27", "29"];

    public static bool Contains(string? code) => code is not null && All.Contains(code);
}
