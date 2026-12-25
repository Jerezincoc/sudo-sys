using System.Globalization;

namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>
/// Ordem de cálculo pelo grafo de dependências. Os nós são as rubricas e os totais que o motor calcula; o
/// que uma fórmula cita precisa ser calculado antes dela.
/// </summary>
internal static class CalculationOrder
{
    public static string Node(int code) => code.ToString(CultureInfo.InvariantCulture);

    public static (IReadOnlyList<string> Order, IReadOnlyList<string>? Cycle) Resolve(
        IReadOnlyDictionary<int, RubricDefinition> rubrics)
    {
        var graph = Graph(rubrics);
        var order = new List<string>(graph.Count);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        List<string>? cycle = null;

        void Visit(string node)
        {
            if (cycle is not null || done.Contains(node))
            {
                return;
            }

            var start = path.IndexOf(node);
            if (start >= 0)
            {
                cycle = [.. path.Skip(start), node];
                return;
            }

            path.Add(node);
            foreach (var next in graph[node].Where(graph.ContainsKey))
            {
                Visit(next);
            }

            path.RemoveAt(path.Count - 1);
            done.Add(node);
            order.Add(node);
        }

        foreach (var node in graph.Keys)
        {
            Visit(node);
        }

        return (order, cycle);
    }

    private static SortedDictionary<string, List<string>> Graph(IReadOnlyDictionary<int, RubricDefinition> rubrics)
    {
        List<string> Where(Func<RubricDefinition, bool> matches) =>
            [.. rubrics.Where(pair => matches(pair.Value)).Select(pair => Node(pair.Key)).Order(StringComparer.Ordinal)];

        bool Counts(RubricDefinition r) => r.Type is RubricType.Earning or RubricType.Deduction;

        var graph = new SortedDictionary<string, List<string>>(StringComparer.Ordinal)
        {
            [Variables.Tp] = Where(r => r.Type == RubricType.Earning),
            [Variables.Td] = [.. Where(r => r.Type == RubricType.Deduction), Variables.Inss, Variables.Irrf],
            [Variables.Binss] = Where(r => Counts(r) && r.Inss),
            [Variables.Inss] = [Variables.Binss],
            [Variables.Birrf] = Where(r => Counts(r) && r.Irrf),
            [Variables.Irrf] = [Variables.Birrf, Variables.Inss],
            [Variables.Bfgts] = Where(r => Counts(r) && r.Fgts),
            [Variables.Fgts] = [Variables.Bfgts],
            [Variables.Liq] = [Variables.Tp, Variables.Td],
        };
        foreach (var (code, rubric) in rubrics)
        {
            graph[Node(code)] =
            [
                .. rubric.Formula.ValueCodes.Select(Node),
                .. rubric.Formula.Variables.Where(Variables.Computed.Contains),
            ];
        }

        return graph;
    }
}
