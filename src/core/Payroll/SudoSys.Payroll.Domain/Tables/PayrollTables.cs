namespace SudoSys.Payroll.Domain.Tables;

/// <summary>Todas as versões disponíveis; o cálculo escolhe a vigente na competência.</summary>
public sealed record PayrollTables(
    IReadOnlyList<InssTable> Inss,
    IReadOnlyList<IrrfTable> Irrf,
    IReadOnlyList<FgtsTable> Fgts);
