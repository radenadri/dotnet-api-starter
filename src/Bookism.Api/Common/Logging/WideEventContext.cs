namespace Bookism.Api.Common.Logging;

/// <summary>
/// Per-request accumulator for high-cardinality business context and error metadata.
/// Services and filters enrich this context instead of emitting scattered log lines.
/// </summary>
public interface IWideEventContext
{
    void SetBusiness(string key, object? value);
    void SetError(Exception exception);
    IReadOnlyDictionary<string, object?> Business { get; }
    object? Error { get; }
}

/// <summary>
/// Default scoped implementation of <see cref="IWideEventContext"/> for a single HTTP request.
/// </summary>
public sealed class WideEventContext : IWideEventContext
{
    private readonly Dictionary<string, object?> _business = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, object?> Business => _business;
    public object? Error { get; private set; }

    public void SetBusiness(string key, object? value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        _business[key] = value;
    }

    public void SetError(Exception exception)
    {
        Error = new
        {
            type = exception.GetType().Name,
            message = exception.Message
        };
    }
}
