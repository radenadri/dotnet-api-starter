namespace Bookism.Api.Common.Options;

/// <summary>
/// Holds immutable deployment and environment metadata attached to every canonical wide event.
/// Enables correlating production anomalies with specific releases, commits, or replicas.
/// </summary>
public sealed class ServiceMetadataOptions
{
    public const string SectionName = "ServiceMetadata";

    public string ServiceName { get; set; } = "bookism";
    public string Version { get; set; } = "1.0.0";
    public string Environment { get; set; } = "Development";
    public string CommitHash { get; set; } = "unknown";
    public string Region { get; set; } = "local";
    public string InstanceId { get; set; } = System.Environment.MachineName;
}
