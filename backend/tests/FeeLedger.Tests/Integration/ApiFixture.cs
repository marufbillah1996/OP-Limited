using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace FeeLedger.Tests.Integration;

/// <summary>
/// Boots the real application against a real PostgreSQL and a real Redis (throw-away Docker
/// containers), so the tests exercise the same locks, constraints and triggers as production.
///
/// TWO application instances are started against the same database and the same Redis. The
/// concurrency tests spread their requests over both, which is how "several instances in
/// production" is proven instead of assumed.
///
/// To run against servers you already have (no Docker), set FEELEDGER_TEST_POSTGRES and
/// FEELEDGER_TEST_REDIS to their connection strings.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;
    private RedisContainer? _redis;
    private WebApplicationFactory<Program>? _instanceA;
    private WebApplicationFactory<Program>? _instanceB;

    public string PostgresConnectionString { get; private set; } = string.Empty;
    public string RedisConnectionString { get; private set; } = string.Empty;

    /// <summary>HTTP client of application instance A.</summary>
    public HttpClient A { get; private set; } = null!;

    /// <summary>HTTP client of application instance B.</summary>
    public HttpClient B { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var externalPostgres = Environment.GetEnvironmentVariable("FEELEDGER_TEST_POSTGRES");
        var externalRedis = Environment.GetEnvironmentVariable("FEELEDGER_TEST_REDIS");

        if (string.IsNullOrWhiteSpace(externalPostgres))
        {
            _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        }

        if (string.IsNullOrWhiteSpace(externalRedis))
        {
            _redis = new RedisBuilder("redis:7-alpine").Build();
        }

        await Task.WhenAll(
            _postgres?.StartAsync() ?? Task.CompletedTask,
            _redis?.StartAsync() ?? Task.CompletedTask);

        PostgresConnectionString = _postgres?.GetConnectionString() ?? externalPostgres!;
        RedisConnectionString = _redis?.GetConnectionString() ?? externalRedis!;

        // Program.cs reads its connection strings while the host is being built, so they are
        // supplied the same way a deployment supplies them: as environment variables.
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", PostgresConnectionString);
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis", RedisConnectionString);

        _instanceA = new WebApplicationFactory<Program>();
        A = _instanceA.CreateClient();

        _instanceB = new WebApplicationFactory<Program>();
        B = _instanceB.CreateClient();
    }

    public async Task DisposeAsync()
    {
        A?.Dispose();
        B?.Dispose();

        if (_instanceA is not null)
        {
            await _instanceA.DisposeAsync();
        }

        if (_instanceB is not null)
        {
            await _instanceB.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_redis is not null)
        {
            await _redis.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
