namespace Bookism.Shared.Health;

/// <summary>
/// Abstraction for verifying primary database connectivity without coupling
/// the API host health probe to a specific module's DbContext.
/// </summary>
public interface IDatabaseHealthCheck
{
    Task<bool> CanConnectAsync(CancellationToken ct = default);
}
