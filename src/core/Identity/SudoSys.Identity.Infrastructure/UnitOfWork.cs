using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Application;

namespace SudoSys.Identity.Infrastructure;

public sealed class UnitOfWork(IdentityDbContext context) : IUnitOfWork
{
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // As instâncias rastreadas estão velhas: descartá-las obriga a releitura.
            context.ChangeTracker.Clear();
            throw new ConcurrencyConflictException("The record was changed by another operation.", exception);
        }
    }
}
