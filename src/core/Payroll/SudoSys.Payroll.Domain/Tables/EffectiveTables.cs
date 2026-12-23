using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

internal static class EffectiveTables
{
    /// <summary>Falha fechado: sem versão vigente, ou com duas no mesmo início, não há cálculo.</summary>
    public static Result<T> Select<T>(IEnumerable<T> tables, Competencia competencia, string tax)
        where T : IEffectiveDated
    {
        var latest = tables
            .Where(table => table.EffectiveFrom <= competencia)
            .GroupBy(table => table.EffectiveFrom)
            .MaxBy(group => group.Key)?
            .ToList();

        return latest switch
        {
            null => Result.Failure<T>(new Error(
                $"payroll.{tax}_table_not_found", $"No {tax} table is effective for {competencia}.")),
            [var table] => Result.Success(table),
            _ => Result.Failure<T>(new Error(
                $"payroll.{tax}_table_ambiguous", $"More than one {tax} table starts in the same competencia.")),
        };
    }
}
