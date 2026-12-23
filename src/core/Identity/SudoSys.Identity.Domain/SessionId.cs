using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

public readonly record struct SessionId
{
    private SessionId(Guid value)
    {
        Value = value;
    }

    public Guid Value { get; }

    public static SessionId New() => new(Guid.CreateVersion7());

    public static Result<SessionId> From(Guid value) => value == Guid.Empty
        ? Result.Failure<SessionId>(new Error("session_id.empty", "Session identifier cannot be empty."))
        : Result.Success(new SessionId(value));
}
