using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Application;

/// <summary>Tabelas legais publicadas e quais delas uma pessoa já conferiu no texto oficial.</summary>
public sealed record LegalTables(PayrollTables Tables, IReadOnlyCollection<(string Tax, Competencia EffectiveFrom)> Verified);

/// <summary>Dados legais são nacionais: valem para qualquer Escritório.</summary>
public interface ILegalTableStore
{
    Task<LegalTables> LoadAsync(CancellationToken cancellationToken);
}
