using Fff.Platform.FaultReports;
using Fff.Platform.Mail;
using Fff.Platform.Shared;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var database = builder.Configuration.GetConnectionString("Database");
if (string.IsNullOrWhiteSpace(database))
    throw new InvalidOperationException("Missing configuration: ConnectionStrings:Database");

builder.AddTelemetry();
builder.Services.AddDbContext<PlatformDbContext>(options => options.UseNpgsql(database));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.TypeInfoResolverChain.Insert(0, SharedJson.Default));
builder.AddPublicForms();
builder.AddHourlyJobs();
builder.AddMail();
builder.AddFaultReports();

var app = builder.Build();

// "migrate" updates the database and exits: a deploy runs it from the same image, before the new version starts.
if (args is ["migrate"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.MigrateAsync();
    return;
}

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // A request the server could not read is the sender's fault, not ours.
    StatusCodeSelector = exception => exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseCors();
app.UseRateLimiter();
app.MapOpenApi().AllowAnonymous();

// Asks the database, so never point a host's repeated probe at it: that would keep Neon awake.
app.MapGet("/health", async (PlatformDbContext db, CancellationToken cancellationToken) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? Results.Ok()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable))
    .Produces(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status503ServiceUnavailable)
    .AllowAnonymous();

app.MapHourlyJobs();
app.MapFaultReports();

app.Run();
