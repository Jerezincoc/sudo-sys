using SudoSys.SharedKernel;

namespace SudoSys.Api;

/// <summary>Erros no formato problem+json, com o campo <c>code</c>.</summary>
public static class Problems
{
    public static IResult Result(int status, string code, string? detail = null) =>
        Results.Problem(detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult Result(int status, Error error) => Result(status, error.Code, error.Message);

    public static Task Write(HttpContext http, int status, string code) => Result(status, code).ExecuteAsync(http);
}
