using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Rubrics;

public static class RubricCatalog
{
    /// <summary>
    /// Confere o conjunto de rubricas vigentes numa mesma competência: toda citação existe e não há ciclo.
    /// Precisa ser refeito a cada gravação, porque mudar a incidência de uma rubrica pode fechar um ciclo
    /// por meio de outra.
    /// </summary>
    public static Result Validate(IReadOnlyDictionary<int, RubricDefinition> rubrics)
    {
        ArgumentNullException.ThrowIfNull(rubrics);
        foreach (var (code, rubric) in rubrics.OrderBy(pair => pair.Key))
        {
            var cited = rubric.Formula.ValueCodes.Concat(rubric.Formula.ReferenceCodes);
            foreach (var missing in cited.Where(other => !rubrics.ContainsKey(other)).Order())
            {
                return Result.Failure(new Error(
                    "payroll.rubric.unknown_reference", $"Rubric {code} cites rubric {missing}, which does not exist."));
            }
        }

        var (_, cycle) = CalculationOrder.Resolve(rubrics);
        return cycle is null ? Result.Success() : Result.Failure(Cycle(cycle));
    }

    internal static Error Cycle(IEnumerable<string> path) => new(
        "payroll.rubric.cycle", $"Circular formula: {string.Join(" -> ", path)}.");
}
