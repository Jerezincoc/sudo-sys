using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>Descobre o escritório da instalação, antes de haver escritório corrente.</summary>
public interface IOfficeDirectory
{
    Task<OfficeId?> FindOfficeIdAsync(CancellationToken cancellationToken);
}
