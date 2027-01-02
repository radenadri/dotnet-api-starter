using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;

namespace Bookism.Api.Common.Services;

/// <summary>
/// Service abstraction for hybrid L1 (Memory) + L2 (Redis) caching powered by FusionCache.
/// Provides stampede protection, fail-safe fallback, TTL management, and prefix invalidation.
/// </summary>
public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, TimeSpan absoluteExpiry, TimeSpan? slidingExpiry = null, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
    Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default);
}

/// <summary>
/// Hybrid cache implementation backed by FusionCache (L1 Memory + L2 Redis distributed cache).
/// Fails gracefully with warning logging when Redis is unavailable so callers fall back to PostgreSQL.
/// </summary>
public class CacheService : ICacheService
{
    private readonly IFusionCache _fusionCache;
    private readonly IConnectionMultiplexer? _redisConnection;
    private readonly ILogger<CacheService> _logger;

    public CacheService(
        IFusionCache fusionCache,
        ILogger<CacheService> logger,
        IConnectionMultiplexer? redisConnection = null)
    {
        _fusionCache = fusionCache;
        _logger = logger;
        _redisConnection = redisConnection;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        try
        {
            var result = await _fusionCache.TryGetAsync<T>(key, token: ct);
            return result.HasValue ? result.Value : default;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache read failed for key {Key}. Bypassing cache to query database directly.", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan absoluteExpiry, TimeSpan? slidingExpiry = null, CancellationToken ct = default)
    {
        if (value == null) return;

        try
        {
            var options = new FusionCacheEntryOptions(absoluteExpiry)
            {
                IsFailSafeEnabled = true,
                FailSafeMaxDuration = absoluteExpiry.Add(TimeSpan.FromMinutes(30))
            };
            await _fusionCache.SetAsync(key, value, options, token: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache write failed for key {Key}. Value was not cached.", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        try
        {
            await _fusionCache.RemoveAsync(key, token: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache eviction failed for key {Key}.", key);
        }
    }

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        if (_redisConnection == null || !_redisConnection.IsConnected)
        {
            _logger.LogWarning("Redis connection is unavailable. Skipping prefix eviction for pattern {Prefix}*.", prefix);
            return;
        }

        try
        {
            var endpoints = _redisConnection.GetEndPoints();
            if (endpoints.Length == 0) return;

            var server = _redisConnection.GetServer(endpoints[0]);
            var db = _redisConnection.GetDatabase();

            var keys = server.Keys(pattern: prefix + "*").ToArray();
            if (keys.Length > 0)
            {
                await db.KeyDeleteAsync(keys);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis prefix eviction failed for pattern {Prefix}*.", prefix);
        }
    }
}
