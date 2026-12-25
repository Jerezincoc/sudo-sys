using Microsoft.EntityFrameworkCore;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal sealed class RubricStore(PayrollDbContext context) : IRubricStore
{
    public OfficeId OfficeId => context.RequiredOfficeId;

    public async Task<IReadOnlyList<StoredRubric>> LoadAsync(CancellationToken cancellationToken)
    {
        var rubrics = await context.Set<Rubric>().AsNoTracking().ToListAsync(cancellationToken);
        var versions = (await context.Set<RubricVersion>().AsNoTracking().ToListAsync(cancellationToken))
            .ToLookup(version => version.RubricId);
        return [.. rubrics.Select(rubric => new StoredRubric(rubric, [.. versions[rubric.Id]]))];
    }

    public async Task<Result<T>> ChangeAsync<T>(
        Func<Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var key = $"payroll.rubrics:{OfficeId.Value}";
        await context.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        var result = await work();
        if (result.IsSuccess)
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public void Add(Rubric rubric) => context.Add(rubric);

    public void Add(RubricVersion version) => context.Add(version);
}
