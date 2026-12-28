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

var app = builder.Build();

app.UseExceptionHandler();
app.MapOpenApi().AllowAnonymous();

// Asks the database, so never point a host's repeated probe at it: that would keep Neon awake.
app.MapGet("/health", async (PlatformDbContext db, CancellationToken cancellationToken) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? Results.Ok()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable))
    .Produces(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status503ServiceUnavailable)
    .AllowAnonymous();

app.Run();
