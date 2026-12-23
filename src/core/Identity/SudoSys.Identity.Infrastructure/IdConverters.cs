using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

internal sealed class UserIdConverter() : ValueConverter<UserId, Guid>(id => id.Value, value => UserId.From(value).Value);

internal sealed class RoleIdConverter() : ValueConverter<RoleId, Guid>(id => id.Value, value => RoleId.From(value).Value);

internal sealed class OfficeIdConverter() : ValueConverter<OfficeId, Guid>(id => id.Value, value => OfficeId.From(value).Value);

internal sealed class SessionIdConverter() : ValueConverter<SessionId, Guid>(id => id.Value, value => SessionId.From(value).Value);
