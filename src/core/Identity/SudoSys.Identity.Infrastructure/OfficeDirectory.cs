using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

public sealed class OfficeDirectory(DbContextOptions<IdentityDbContext> options) : IOfficeDirectory
{
    public async Task<OfficeId?> FindOfficeIdAsync(CancellationToken cancellationToken)
    {
        // A tabela de escritórios é a única sem filtro por escritório: tem no máximo uma linha.
        await using var context = new IdentityDbContext(options, new NoTenantContext());
        var office = await context.Set<Office>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return office?.Id;
    }

    private sealed class NoTenantContext : ITenantContext
    {
        public OfficeId? OfficeId => null;
    }
}
