namespace Fff.Platform.Shared;

/// <summary>The one shape of every expected error.</summary>
public sealed record ErrorResponse(string Code, IReadOnlyList<string> Errors);

public static class Errors
{
    /// <summary>
    /// A request that could not be read is told so in the usual shape. Anything else is our fault,
    /// and answered with a bare 500.
    /// </summary>
    public static void UseErrors(this WebApplication app)
    {
        // For answers with no body, which is what the framework gives when it cannot read a form.
        app.UseStatusCodePages(async pages =>
        {
            var response = pages.HttpContext.Response;
            var error = response.StatusCode switch
            {
                StatusCodes.Status413PayloadTooLarge => new ErrorResponse("too_large", ["Det du skickar är för stort. Har du bifogat bilder, prova med färre eller mindre."]),
                StatusCodes.Status400BadRequest => new ErrorResponse("unreadable", ["Formuläret kunde inte läsas."]),
                _ => null,
            };
            if (error is not null)
                await response.WriteAsJsonAsync(error, SharedJson.Default.ErrorResponse);
        });
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = _ => Task.CompletedTask,
            StatusCodeSelector = exception => exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
            // The sender's mistake, which must not reach a person's phone.
            SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException,
        });
    }

    public static IResult ToHttp(this Failure failure) => Results.Json(
        new ErrorResponse(failure.Code, failure.Messages),
        SharedJson.Default.ErrorResponse,
        statusCode: failure.Kind switch
        {
            FailureKind.Invalid => StatusCodes.Status400BadRequest,
            FailureKind.NotSignedIn => StatusCodes.Status401Unauthorized,
            FailureKind.Refused => StatusCodes.Status403Forbidden,
            FailureKind.NotFound => StatusCodes.Status404NotFound,
            FailureKind.Conflict => StatusCodes.Status409Conflict,
            FailureKind.TooMany => StatusCodes.Status429TooManyRequests,
            FailureKind.Unavailable => StatusCodes.Status502BadGateway,
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        });
}
