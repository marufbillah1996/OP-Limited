using System.Text.Json;
using StackExchange.Redis;

namespace FeeLedger.Api.Infrastructure.Redis;

/// <summary>
/// Cache-aside store for the read-mostly catalogue (branches, programs with their courses and
/// current fees). These lists are fetched on almost every screen and change a few times a year.
///
/// Rules this cache follows:
///  * Only data that may be a few seconds stale without costing money lives here. Dues,
///    payments and the collection report are always read from PostgreSQL.
///  * Admission never trusts the cached fee - it re-reads the fee from PostgreSQL.
///  * Writes delete the key after the database commit; a TTL bounds staleness if that delete is lost.
///  * Every Redis failure is treated as a cache miss. Redis being down slows the app, never breaks it.
/// </summary>
public interface ICatalogCache
{
    Task<T?> GetAsync<T>(string key) where T : class;

    Task SetAsync<T>(string key, T value) where T : class;

    Task RemoveAsync(string key);
}

public sealed class RedisCatalogCache(IConnectionMultiplexer redis, ILogger<RedisCatalogCache> logger) : ICatalogCache
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<T?> GetAsync<T>(string key) where T : class
    {
        if (!redis.IsConnected)
        {
            return null;
        }

        try
        {
            var value = await redis.GetDatabase().StringGetAsync(key);
            return value.HasValue ? JsonSerializer.Deserialize<T>((string)value!, Json) : null;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
        {
            logger.LogWarning("Cache read failed for {Key}: {Message}", key, ex.Message);
            return null;
        }
    }

    public async Task SetAsync<T>(string key, T value) where T : class
    {
        if (!redis.IsConnected)
        {
            return;
        }

        try
        {
            await redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(value, Json), Ttl);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning("Cache write failed for {Key}: {Message}", key, ex.Message);
        }
    }

    public async Task RemoveAsync(string key)
    {
        if (!redis.IsConnected)
        {
            return;
        }

        try
        {
            await redis.GetDatabase().KeyDeleteAsync(key);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning("Cache invalidation failed for {Key}; it will expire within {Minutes} minutes: {Message}", key, Ttl.TotalMinutes, ex.Message);
        }
    }
}
