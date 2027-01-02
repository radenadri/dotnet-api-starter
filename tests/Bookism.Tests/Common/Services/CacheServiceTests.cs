using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using ZiggyCreatures.Caching.Fusion;
using Bookism.Api.Common.Services;

namespace Bookism.Tests.Common.Services;

/// <summary>
/// Unit tests for CacheService backed by FusionCache (L1 memory + fail-safe).
/// </summary>
public class CacheServiceTests : IDisposable
{
    private readonly FusionCache _fusionCache;
    private readonly CacheService _cacheService;

    public CacheServiceTests()
    {
        _fusionCache = new FusionCache(new FusionCacheOptions());
        _cacheService = new CacheService(
            _fusionCache,
            NullLogger<CacheService>.Instance,
            null
        );
    }

    [Fact]
    public async Task SetAndGetAsync_ShouldStoreAndRetrieveValue()
    {
        var key = "test-key";
        var sample = new TestPayload("value123");

        await _cacheService.SetAsync(key, sample, TimeSpan.FromMinutes(5));
        var result = await _cacheService.GetAsync<TestPayload>(key);

        result.ShouldNotBeNull();
        result.Data.ShouldBe("value123");
    }

    [Fact]
    public async Task GetAsync_WhenKeyDoesNotExist_ShouldReturnNull()
    {
        var result = await _cacheService.GetAsync<TestPayload>("missing-key");
        result.ShouldBeNull();
    }

    [Fact]
    public async Task RemoveAsync_ShouldEvictCachedEntry()
    {
        var key = "remove-key";
        await _cacheService.SetAsync(key, new TestPayload("temp"), TimeSpan.FromMinutes(5));

        await _cacheService.RemoveAsync(key);
        var result = await _cacheService.GetAsync<TestPayload>(key);

        result.ShouldBeNull();
    }

    [Fact]
    public async Task RemoveByPrefixAsync_WhenRedisUnavailable_ShouldNotThrow()
    {
        var act = async () => await _cacheService.RemoveByPrefixAsync("books:list:");
        await Should.NotThrowAsync(act);
    }

    public void Dispose()
    {
        _fusionCache.Dispose();
    }

    private record TestPayload(string Data);
}
