using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;
using EntryType = SudoSys.Payroll.Domain.Runs.EntryType;

namespace SudoSys.Payroll.Application;

/// <summary>
/// O que o cálculo precisa saber do vínculo, lido do Cadastro por quem chama (OD-013).
/// <see cref="Salary"/> é o vigente na competência.
/// </summary>
public sealed record CalculationSubject(
    Guid EmploymentId, CompanyId CompanyId, DateOnly AdmissionDate, Money Salary, string Cpf,
    DateOnly? TerminationDate = null);

public sealed record CalculationTotals(
    Money Earnings, Money Deductions, Money Inss, Money Irrf, Money Net, Money Fgts);

/// <summary>Linha do holerite: <c>salary</c>, <c>earning</c>, <c>deduction</c>, <c>inss</c> ou <c>irrf</c>.</summary>
public sealed record CalculationLine(
    string Kind, string? Description, Money Amount, bool? Inss, bool? Irrf, bool? Fgts);

/// <summary>Um passo da memória; os valores intermediários não são arredondados.</summary>
public sealed record CalculationStepData(
    string Tax, string Kind, decimal Base, decimal? Rate, decimal Value, int? Quantity);

public sealed record CalculationTable(string Tax, Competencia EffectiveFrom, string Source);

/// <summary>Resultado de um vínculo com tudo o que é preciso para explicá-lo depois (OD-020).</summary>
public sealed record CalculationData(
    string Fingerprint,
    Money Salary,
    bool MonthSalaryInformed,
    int Dependents,
    Competencia PaymentMonth,
    DateOnly AdmissionDate,
    int RoundingDecimals,
    MidpointRounding RoundingMode,
    string EngineVersion,
    bool UsedSimplifiedDiscount,
    CalculationTotals Totals,
    Money InssBase,
    Money IrrfBase,
    Money FgtsBase,
    IReadOnlyList<CalculationTable> Tables,
    IReadOnlyList<CalculationLine> Lines,
    IReadOnlyList<CalculationStepData> Steps);

/// <summary>
/// Fora da folha, impedida (com o código), calculada ou, no mês da saída, à espera da rescisão
/// (<see cref="Termination"/>).
/// </summary>
public sealed record LineEvaluation(
    bool OffPayroll, string? Impediment, CalculationData? Calculation, IReadOnlyList<string> Warnings,
    bool Termination = false);

/// <summary>
/// Calcula um vínculo com as entradas atuais, sem gravar. O mesmo caminho serve para calcular e para saber
/// se o resultado gravado continua valendo.
/// </summary>
public static class PayrollEvaluator
{
    public const string MonthSalaryRequired = "payroll.movement.month_salary_required";

    public const string EmploymentTerminated = "payroll.employment_terminated";

    public static LineEvaluation Evaluate(
        PayrollRun run, CalculationSubject subject, MovementContent content, LegalTables legal,
        RoundingPolicy rounding)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(legal);
        ArgumentNullException.ThrowIfNull(rounding);
        // A linha do mês da saída é o espelho da rescisão, que ainda não se calcula: sem valores, mesmo com
        // movimento gravado.
        if (ExitMonth(run, subject.TerminationDate))
        {
            return new(false, null, null, [], Termination: true);
        }

        if (content.OffPayroll)
        {
            return new(true, null, null, []);
        }

        // Só chega aqui quem já tinha registro numa folha posterior ao mês da saída: não se calcula salário.
        if (Departed(run, subject.TerminationDate))
        {
            return new(false, EmploymentTerminated, null, []);
        }

        if (NeedsMonthSalary(run, subject.AdmissionDate, content))
        {
            return new(false, MonthSalaryRequired, null, []);
        }

        var salary = content.MonthSalary ?? subject.Salary;
        var calculated = PayslipCalculator.Calculate(
            run.Competence, run.PaymentMonth, salary, [.. content.Entries.Select(Entry)], content.Dependents,
            legal.Tables, rounding);
        if (calculated.IsFailure)
        {
            return new(false, calculated.Error.Code, null, []);
        }

        var payslip = calculated.Value;
        var warnings = payslip.Inss.TableEffectiveFrom.Year < run.Competence.Year
            || payslip.Irrf.Tax.TableEffectiveFrom.Year < run.PaymentMonth.Year
                ? new[] { "payroll.table_from_previous_year" }
                : [];
        return new(false, null, Data(run, subject, content, payslip, legal.Tables, rounding), warnings);
    }

    /// <summary>
    /// O vínculo terminou até o último dia da competência: não tem cálculo, lançamento nem cópia nela.
    /// </summary>
    internal static bool Departed(PayrollRun run, DateOnly? termination) => termination <= run.LastDayOfCompetence;

    /// <summary>Terminou antes de a competência começar: não faz parte da folha.</summary>
    internal static bool LeftBefore(PayrollRun run, DateOnly? termination) => termination < run.FirstDayOfCompetence;

    internal static bool ExitMonth(PayrollRun run, DateOnly? termination) =>
        Departed(run, termination) && !LeftBefore(run, termination);

    // Sem proporcional definido, quem entrou no meio do mês precisa do salário do mês informado.
    internal static bool NeedsMonthSalary(PayrollRun run, DateOnly admission, MovementContent content) =>
        admission.Day > 1
        && (admission.Year, admission.Month) == (run.Competence.Year, run.Competence.Month)
        && !content.OffPayroll && content.MonthSalary is null;

    private static PayslipEntry Entry(EntryContent entry) => new(
        entry.Description,
        entry.Type == EntryType.Earning
            ? Domain.Calculation.EntryType.Earning
            : Domain.Calculation.EntryType.Discount,
        entry.Amount, entry.Inss, entry.Irrf, entry.Fgts);

    private static CalculationData Data(
        PayrollRun run, CalculationSubject subject, MovementContent content, Payslip payslip, PayrollTables tables,
        RoundingPolicy rounding)
    {
        var inss = payslip.Inss.Total;
        var irrf = payslip.Irrf.Total;
        List<CalculationLine> lines =
        [
            new("salary", null, payslip.Salary, true, true, true),
            .. content.Entries.Select(entry => new CalculationLine(
                entry.Type == EntryType.Earning ? "earning" : "deduction",
                entry.Description, entry.Amount, entry.Inss, entry.Irrf, entry.Fgts)),
            new("inss", null, inss, null, null, null),
            new("irrf", null, irrf, null, null, null)
        ];
        return new CalculationData(
            Fingerprint(run, subject.AdmissionDate, content, payslip, tables, rounding),
            payslip.Salary,
            content.MonthSalary is not null,
            content.Dependents,
            run.PaymentMonth,
            subject.AdmissionDate,
            rounding.Decimals,
            rounding.Mode,
            PayslipCalculator.EngineVersion,
            payslip.Irrf.UsedSimplifiedDiscount,
            // Os descontos incluem INSS e IRRF: proventos − descontos = líquido.
            new CalculationTotals(
                payslip.Gross, payslip.Discounts + inss + irrf, inss, irrf, payslip.Net, payslip.Fgts.Total),
            payslip.Bases.Inss.Total,
            payslip.Bases.Irrf.Total,
            payslip.Bases.Fgts.Total,
            [
                new("inss", payslip.Inss.TableEffectiveFrom, payslip.Inss.TableSource),
                new("irrf", payslip.Irrf.Tax.TableEffectiveFrom, payslip.Irrf.Tax.TableSource),
                new("fgts", payslip.Fgts.TableEffectiveFrom, payslip.Fgts.TableSource)
            ],
            lines,
            [
                .. Steps("inss", payslip.Inss.Steps),
                .. Steps("irrf", payslip.Irrf.Steps),
                .. Steps("fgts", payslip.Fgts.Steps)
            ]);
    }

    private static IEnumerable<CalculationStepData> Steps(string tax, IReadOnlyList<CalculationStep> steps) =>
        steps.Select(step => new CalculationStepData(
            tax, step.Kind.ToString(), step.Base.Amount, step.Rate, step.Value.Amount, step.Quantity));

    // Só o que muda números ou o que o holerite mostra: justificativa e motivo do movimento ficam de fora.
    // Os valores das tabelas entram, para uma correção na própria vigência também ser percebida.
    private static string Fingerprint(
        PayrollRun run, DateOnly admission, MovementContent content, Payslip payslip, PayrollTables tables,
        RoundingPolicy rounding)
    {
        var text = new StringBuilder();
        void Add(params object?[] values)
        {
            foreach (var value in values)
            {
                var item = value switch
                {
                    null => "",
                    // Sem zeros à direita: 3000 e 3000,00 são a mesma entrada.
                    decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
                    Money money => money.Amount.ToString("0.############################", CultureInfo.InvariantCulture),
                    DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
                };
                text.Append(item.Length).Append(':').Append(item).Append(';');
            }
        }

        Add(PayslipCalculator.EngineVersion, rounding.Decimals, rounding.Mode, run.Competence, run.PaymentMonth);
        Add(admission, payslip.Salary, content.MonthSalary is not null, content.Dependents, content.Entries.Count);
        foreach (var entry in content.Entries)
        {
            Add(entry.Description, entry.Type, entry.Amount, entry.Inss, entry.Irrf, entry.Fgts);
        }

        var inss = tables.Inss.Single(table => table.EffectiveFrom == payslip.Inss.TableEffectiveFrom);
        Add(inss.EffectiveFrom, inss.Source, inss.Bands.Count);
        foreach (var band in inss.Bands)
        {
            Add(band.UpTo, band.Rate);
        }

        var irrf = tables.Irrf.Single(table => table.EffectiveFrom == payslip.Irrf.Tax.TableEffectiveFrom);
        Add(irrf.EffectiveFrom, irrf.Source, irrf.Bands.Count);
        foreach (var band in irrf.Bands)
        {
            Add(band.UpTo, band.Rate, band.Deduction);
        }

        Add(irrf.DependentDeduction, irrf.SimplifiedDiscount, irrf.WithholdingWaiverLimit);
        var reduction = irrf.Reduction;
        Add(reduction?.FullReductionUpTo, reduction?.MaxReduction, reduction?.PhaseOutUpTo, reduction?.Intercept,
            reduction?.Slope);
        var fgts = tables.Fgts.Single(table => table.EffectiveFrom == payslip.Fgts.TableEffectiveFrom);
        Add(fgts.EffectiveFrom, fgts.Source, fgts.Rate);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
