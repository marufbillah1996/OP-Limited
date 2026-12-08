using System.Diagnostics;
using StackExchange.Redis;

namespace FeeLedger.Api.Infrastructure.Redis;

/// <summary>
/// A per-student mutex shared by every application instance.
///
/// IMPORTANT - what this lock is and is not:
///  * It is a GATE. Requests for the same student queue here, in Redis, instead of each holding a
///    PostgreSQL connection while blocked on the same row.
///  * It is NOT the correctness guarantee. A Redis lock can expire early or vanish in a failover,
///    so the payment transaction still takes `SELECT ... FOR UPDATE` on the student row.
///
/// Because PostgreSQL is the real guard, this gate "fails open": when Redis is down, slow, or the
/// wait runs out, the request simply carries on and is serialised by the row lock instead.
/// </summary>
public interface IStudentLock
{
    Task<IAsyncDisposable> AcquireAsync(long studentId, CancellationToken cancellationToken);
}

public sealed class RedisStudentLock(IConnectionMultiplexer redis, ILogger<RedisStudentLock> logger) : IStudentLock
{
    /// <summary>Auto-expiry, so a crashed instance cannot leave a student locked for ever.</summary>
    private static readonly TimeSpan LockTtl = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a request queues here before falling through to the database row lock.
    /// Kept short on purpose: polling a Redis key is not a fair queue, so under extreme contention
    /// one unlucky request can be overtaken again and again. (The first load test, with a 5 s wait
    /// and a fixed retry delay, showed exactly that: a 5.6 s outlier.) PostgreSQL's row-lock queue
    /// IS fair, so a request that has waited this long is better off there.
    /// </summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(1.5);

    /// <summary>Delete the key only if we still own it - never release somebody else's lock.</summary>
    private const string ReleaseScript =
        "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";

    public async Task<IAsyncDisposable> AcquireAsync(long studentId, CancellationToken cancellationToken)
    {
        if (!redis.IsConnected)
        {
            return NoLock.Instance;
        }

        var key = (RedisKey)RedisKeys.StudentLock(studentId);
        var token = Guid.NewGuid().ToString("N");
        var started = Stopwatch.GetTimestamp();

        try
        {
            var db = redis.GetDatabase();
            for (var attempt = 0; ; attempt++)
            {
                // SET key token NX PX ttl - atomic "take it if nobody has it".
                if (await db.StringSetAsync(key, token, LockTtl, When.NotExists))
                {
                    return new Handle(redis, key, token, logger);
                }

                if (Stopwatch.GetElapsedTime(started) >= MaxWait)
                {
                    logger.LogWarning("Waited {Seconds}s for the lock of student {StudentId}; continuing under the database row lock only",
                        MaxWait.TotalSeconds, studentId);
                    return NoLock.Instance;
                }

                // The holder normally finishes within a few milliseconds, so retry quickly at first and
                // back off (2, 4, 8 ... 32 ms). Jitter stops a crowd of waiters from retrying in step.
                var ceiling = Math.Min(2 << Math.Min(attempt, 4), 32);
                await Task.Delay(Random.Shared.Next(ceiling / 2, ceiling + 1), cancellationToken);
            }
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning("Redis lock unavailable ({Message}); continuing under the database row lock only", ex.Message);
            return NoLock.Instance;
        }
    }

    private sealed class Handle(IConnectionMultiplexer redis, RedisKey key, string token, ILogger logger) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, [key], [token]);
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                // Not fatal: the key expires by itself after LockTtl.
                logger.LogWarning("Could not release Redis lock {Key}: {Message}", key, ex.Message);
            }
        }
    }

    private sealed class NoLock : IAsyncDisposable
    {
        public static readonly NoLock Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public static class RedisKeys
{
    private const string Prefix = "feeledger";

    public const string Branches = Prefix + ":catalog:branches:v1";
    public const string Programs = Prefix + ":catalog:programs:v1";

    public static string StudentLock(long studentId) => $"{Prefix}:lock:student:{studentId}";
}
