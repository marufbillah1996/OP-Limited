using System.Text.Json.Serialization;
using FeeLedger.Api.Common;
using FeeLedger.Api.Controllers;
using FeeLedger.Api.Infrastructure.Persistence;
using FeeLedger.Api.Infrastructure.Redis;
using FeeLedger.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------------------------
// Configuration. Everything can be overridden with environment variables:
//   ConnectionStrings__Postgres, ConnectionStrings__Redis, Cors__AllowedOrigins, ASPNETCORE_URLS
// ---------------------------------------------------------------------------------------------
var postgresConnection = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var redisConnection = builder.Configuration.GetConnectionString("Redis")
    ?? throw new InvalidOperationException("ConnectionStrings:Redis is not configured.");

// The brief fixes the backend at http://localhost:8080. Honour an explicit URL/port setting if there is one.
if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]) && string.IsNullOrWhiteSpace(builder.Configuration["http_ports"]))
{
    builder.WebHost.UseUrls("http://localhost:8080");
}

// ---------------------------------------------------------------------------------------------
// Services
// ---------------------------------------------------------------------------------------------
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(postgresConnection)
    .UseSnakeCaseNamingConvention());

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var options = ConfigurationOptions.Parse(redisConnection);

    // Redis is helpful but never required: start without it, fail fast when it is down, and keep reconnecting.
    options.AbortOnConnectFail = false;
    options.ConnectTimeout = 2000;
    options.SyncTimeout = 1000;
    options.AsyncTimeout = 1000;
    options.ConnectRetry = 2;
    options.BacklogPolicy = BacklogPolicy.FailFast;
    options.ClientName = "feeledger-api";
    return ConnectionMultiplexer.Connect(options);
});
builder.Services.AddSingleton<IStudentLock, RedisStudentLock>();
builder.Services.AddSingleton<ICatalogCache, RedisCatalogCache>();

builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<StudentService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<ReportService>();

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services
    .AddControllers()
    .AddJsonOptions(json =>
    {
        json.JsonSerializerOptions.Converters.Add(new BangladeshDateTimeOffsetConverter());
        json.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    })
    .ConfigureApiBehaviorOptions(api =>
    {
        // Body could not be read (bad JSON, text where a number belongs, a decimal amount, ...).
        // Answer in the same shape as our own validation errors, without leaking framework wording.
        api.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(entry => entry.Value is { Errors.Count: > 0 })
                .Select(entry => FieldName(entry.Key))
                .Distinct()
                .ToDictionary(field => field, _ => new[] { "This value is missing or not in the expected format." });

            // The framework adds a generic "body is required" entry next to the real one; keep only the precise field.
            if (errors.Count > 1)
            {
                errors.Remove("body");
            }

            var problem = Problems.Create(StatusCodes.Status400BadRequest, "validation_failed", "Invalid input",
                "The request could not be understood. Please check the values and try again.");
            problem.Instance = context.HttpContext.Request.Path;
            problem.Extensions["errors"] = errors;
            problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

            return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        };
    });

var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "*")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Contains("*"))
    {
        // No login and no cookies, so there is nothing for a foreign origin to steal. Lock this down in production.
        policy.AllowAnyOrigin();
    }
    else
    {
        policy.WithOrigins(allowedOrigins);
    }

    policy.AllowAnyHeader()
        .AllowAnyMethod()
        .WithExposedHeaders(StudentsController.TotalCountHeader, Idempotency.ReplayedHeaderName);
}));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(swagger =>
{
    swagger.SwaggerDoc("v1", new() { Title = "Student Fee & Due Ledger API", Version = "v1" });
    var xml = Path.Combine(AppContext.BaseDirectory, "FeeLedger.Api.xml");
    if (File.Exists(xml))
    {
        swagger.IncludeXmlComments(xml);
    }
});

// ---------------------------------------------------------------------------------------------
// Pipeline
// ---------------------------------------------------------------------------------------------
var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();

app.UseSwagger();
app.UseSwaggerUI(ui => ui.DocumentTitle = "Student Fee & Due Ledger API");

app.MapControllers();

// Liveness: the process is up.
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();

// Readiness: PostgreSQL is required; Redis is reported but optional (the app degrades gracefully without it).
app.MapGet("/health/ready", async (AppDbContext db, IConnectionMultiplexer redis, CancellationToken ct) =>
{
    var postgresUp = await db.Database.CanConnectAsync(ct);
    var body = new
    {
        status = postgresUp ? (redis.IsConnected ? "ready" : "degraded") : "unavailable",
        postgres = postgresUp ? "up" : "down",
        redis = redis.IsConnected ? "up" : "down",
    };
    return postgresUp ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
}).ExcludeFromDescription();

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DatabaseInitializer.MigrateAsync(app.Services);
}

await app.RunAsync();

static string FieldName(string modelStateKey)
{
    // System.Text.Json reports paths such as "$.amount" or "$.courses[0].fee".
    var key = modelStateKey.StartsWith("$.", StringComparison.Ordinal) ? modelStateKey[2..] : modelStateKey;
    return key is "" or "$" or "request" ? "body" : key;
}

/// <summary>Exposed so the integration tests can boot the real application.</summary>
public partial class Program;
