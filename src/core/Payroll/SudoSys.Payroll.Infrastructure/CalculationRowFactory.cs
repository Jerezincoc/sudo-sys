using SudoSys.Payroll.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal static class CalculationRowFactory
{
    public static CalculationData Data(CalculationRow row) => new(
        row.Fingerprint,
        row.Salary,
        row.MonthSalaryInformed,
        row.Dependents,
        row.PaymentMonth,
        row.AdmissionDate,
        row.RoundingDecimals,
        row.RoundingMode,
        row.EngineVersion,
        row.UsedSimplifiedDiscount,
        new CalculationTotals(row.Earnings, row.Deductions, row.Inss, row.Irrf, row.Net, row.Fgts),
        row.InssBase,
        row.IrrfBase,
        row.FgtsBase,
        [
            new("inss", row.InssTableFrom, row.InssTableSource),
            new("irrf", row.IrrfTableFrom, row.IrrfTableSource),
            new("fgts", row.FgtsTableFrom, row.FgtsTableSource)
        ],
        [
            .. row.Lines.OrderBy(line => line.Position).Select(line => new CalculationLine(
                line.Kind, line.Description, line.Amount, line.Inss, line.Irrf, line.Fgts))
        ],
        [
            .. row.Steps.OrderBy(step => step.Position).Select(step => new CalculationStepData(
                step.Tax, step.Kind, step.Base, step.Rate, step.Value, step.Quantity))
        ]);

    public static CalculationRow From(
        OfficeId officeId, Guid runId, Guid employmentId, Guid jobId, CalculationData data, Guid userId,
        DateTimeOffset now)
    {
        var id = Guid.CreateVersion7();
        var tables = data.Tables.ToDictionary(table => table.Tax);
        return new CalculationRow
        {
            Id = id,
            OfficeId = officeId,
            RunId = runId,
            EmploymentId = employmentId,
            JobId = jobId,
            Fingerprint = data.Fingerprint,
            Salary = data.Salary,
            MonthSalaryInformed = data.MonthSalaryInformed,
            Dependents = data.Dependents,
            PaymentMonth = data.PaymentMonth,
            AdmissionDate = data.AdmissionDate,
            RoundingDecimals = data.RoundingDecimals,
            RoundingMode = data.RoundingMode,
            EngineVersion = data.EngineVersion,
            UsedSimplifiedDiscount = data.UsedSimplifiedDiscount,
            Earnings = data.Totals.Earnings,
            Deductions = data.Totals.Deductions,
            Inss = data.Totals.Inss,
            Irrf = data.Totals.Irrf,
            Net = data.Totals.Net,
            Fgts = data.Totals.Fgts,
            InssBase = data.InssBase,
            IrrfBase = data.IrrfBase,
            FgtsBase = data.FgtsBase,
            InssTableFrom = tables["inss"].EffectiveFrom,
            InssTableSource = tables["inss"].Source,
            IrrfTableFrom = tables["irrf"].EffectiveFrom,
            IrrfTableSource = tables["irrf"].Source,
            FgtsTableFrom = tables["fgts"].EffectiveFrom,
            FgtsTableSource = tables["fgts"].Source,
            CreatedBy = userId,
            CreatedAtUtc = now,
            Lines =
            [
                .. data.Lines.Select((line, position) => new CalculationLineRow
                {
                    Id = Guid.CreateVersion7(),
                    OfficeId = officeId,
                    CalculationId = id,
                    Position = position,
                    Kind = line.Kind,
                    Description = line.Description,
                    Amount = line.Amount,
                    Inss = line.Inss,
                    Irrf = line.Irrf,
                    Fgts = line.Fgts
                })
            ],
            Steps =
            [
                .. data.Steps.Select((step, position) => new CalculationStepRow
                {
                    Id = Guid.CreateVersion7(),
                    OfficeId = officeId,
                    CalculationId = id,
                    Position = position,
                    Tax = step.Tax,
                    Kind = step.Kind,
                    Base = step.Base,
                    Rate = step.Rate,
                    Value = step.Value,
                    Quantity = step.Quantity
                })
            ]
        };
    }
}
