namespace Fff.Platform.Shared;

/// <summary>The one shape of every expected error.</summary>
public sealed record ErrorResponse(string Code, IReadOnlyList<string> Errors);

public static class Errors
{
    public static IResult ToHttp(this Failure failure) => Results.Json(
        new ErrorResponse(failure.Code, failure.Messages),
        SharedJson.Default.ErrorResponse,
        statusCode: failure.Kind switch
        {
            FailureKind.Invalid => StatusCodes.Status400BadRequest,
            FailureKind.Refused => StatusCodes.Status403Forbidden,
            FailureKind.NotFound => StatusCodes.Status404NotFound,
            FailureKind.Conflict => StatusCodes.Status409Conflict,
            FailureKind.Unavailable => StatusCodes.Status502BadGateway,
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        });
}
