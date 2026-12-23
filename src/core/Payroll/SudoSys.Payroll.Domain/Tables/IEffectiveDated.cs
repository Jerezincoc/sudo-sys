using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

/// <summary>Tabela legal com vigência (OD-022): vale de uma competência até a próxima versão.</summary>
public interface IEffectiveDated
{
    Competencia EffectiveFrom { get; }

    /// <summary>Norma de onde os valores saíram, exibida na memória de cálculo.</summary>
    string Source { get; }
}
