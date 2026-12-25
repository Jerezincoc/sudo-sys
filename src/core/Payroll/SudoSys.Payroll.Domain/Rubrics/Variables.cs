namespace SudoSys.Payroll.Domain.Rubrics;

/// <summary>Catálogo controlado de siglas que uma fórmula pode usar (PD-006).</summary>
public static class Variables
{
    public const string
        Sb = "SB", Sc = "SC", Sh = "SH", Sd = "SD", Sm = "SM", Hm = "HM", Dm = "DM", Du = "DU", Dr = "DR",
        Dep = "DEP", Ref = "REF", Valor = "VALOR", Fator = "FATOR", Tp = "TP", Td = "TD", Binss = "BINSS",
        Inss = "INSS", Birrf = "BIRRF", Irrf = "IRRF", Bfgts = "BFGTS", Fgts = "FGTS", Liq = "LIQ";

    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Sb] = "Salário do mês (o informado no movimento ou o cadastrado)",
        [Sc] = "Salário contratual cadastrado",
        [Sh] = "Salário-hora: SC ÷ HM",
        [Sd] = "Salário-dia: SC ÷ 30",
        [Sm] = "Salário mínimo da competência",
        [Hm] = "Horas mensais do vínculo (divisor, ex.: 220)",
        [Dm] = "Dias do mês da competência",
        [Du] = "Dias úteis da competência",
        [Dr] = "Domingos e feriados da competência",
        [Dep] = "Dependentes para IRRF",
        [Ref] = "Horas ou dias lançados nesta rubrica",
        [Valor] = "Valor lançado nesta rubrica",
        [Fator] = "Fator cadastrado na rubrica (ex.: 1,5)",
        [Tp] = "Total de proventos",
        [Td] = "Total de descontos, com INSS e IRRF",
        [Binss] = "Base do INSS",
        [Inss] = "INSS do empregado",
        [Birrf] = "Rendimentos tributáveis do IRRF, antes das deduções",
        [Irrf] = "IRRF retido",
        [Bfgts] = "Base do FGTS",
        [Fgts] = "FGTS do mês (encargo, fora do líquido)",
        [Liq] = "Líquido (só rubrica informativa)",
    };

    /// <summary>Siglas cujo valor o motor calcula, e que por isso entram na ordem de cálculo.</summary>
    internal static readonly string[] Computed = [Tp, Td, Binss, Inss, Birrf, Irrf, Bfgts, Fgts, Liq];
}
