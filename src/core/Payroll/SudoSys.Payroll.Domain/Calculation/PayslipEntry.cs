using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public enum EntryType
{
    Earning,
    Discount,
}

/// <summary>
/// Lançamento avulso além do salário. O valor é sempre positivo (o sinal vem do tipo) e as três
/// incidências são informadas por quem lança, sem padrão (PD-005).
/// </summary>
public sealed record PayslipEntry(
    string Description,
    EntryType Type,
    Money Amount,
    bool AffectsInss,
    bool AffectsIrrf,
    bool AffectsFgts);
