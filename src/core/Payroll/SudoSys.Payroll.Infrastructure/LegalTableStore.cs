using Microsoft.EntityFrameworkCore;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal sealed class LegalTableStore(PayrollDbContext context) : ILegalTableStore
{
    public async Task<LegalTables> LoadAsync(CancellationToken cancellationToken)
    {
        var inss = await context.Set<InssTableRow>().AsNoTracking().Include(row => row.Bands)
            .OrderBy(row => row.EffectiveFrom).ToListAsync(cancellationToken);
        var irrf = await context.Set<IrrfTableRow>().AsNoTracking().Include(row => row.Bands)
            .OrderBy(row => row.EffectiveFrom).ToListAsync(cancellationToken);
        var fgts = await context.Set<FgtsTableRow>().AsNoTracking()
            .OrderBy(row => row.EffectiveFrom).ToListAsync(cancellationToken);

        IEnumerable<(string, Competencia)> Verified(string tax, IEnumerable<TableRow> rows) =>
            rows.Where(row => row.OfficiallyVerified).Select(row => (tax, Month(row.EffectiveFrom)));

        return new LegalTables(
            new PayrollTables([.. inss.Select(Inss)], [.. irrf.Select(Irrf)], [.. fgts.Select(Fgts)]),
            [.. Verified("inss", inss), .. Verified("irrf", irrf), .. Verified("fgts", fgts)]);
    }

    private static InssTable Inss(InssTableRow row) => new(
        Month(row.EffectiveFrom),
        row.Source,
        row.Bands.OrderBy(band => band.UpTo).Select(band => new InssBand(new Money(band.UpTo), band.Rate)));

    private static IrrfTable Irrf(IrrfTableRow row) => new(
        Month(row.EffectiveFrom),
        row.Source,
        row.Bands.OrderBy(band => band.Position).Select(band => new IrrfBand(
            band.UpTo is { } upTo ? new Money(upTo) : null, band.Rate, new Money(band.Deduction))),
        new Money(row.DependentDeduction),
        new Money(row.SimplifiedDiscount),
        new Money(row.WithholdingWaiverLimit),
        // Sem redução, as cinco colunas ficam nulas; o banco recusa o preenchimento parcial.
        row.ReductionFullUpTo is { } full
            ? new IrrfReduction(
                new Money(full),
                new Money(row.ReductionMax!.Value),
                new Money(row.ReductionPhaseOutUpTo!.Value),
                new Money(row.ReductionIntercept!.Value),
                row.ReductionSlope!.Value)
            : null);

    private static FgtsTable Fgts(FgtsTableRow row) => new(Month(row.EffectiveFrom), row.Source, row.Rate);

    private static Competencia Month(DateOnly date) => Competencia.Create(date.Year, date.Month).Value;
}
