namespace Bitenovac.RemoteBuildTool.Telemetry;

/// <summary>
/// Represents the coverage one run measured for one project, with the lines and branches it left
/// uncovered.
/// </summary>
internal sealed record CoverageInfo
{
    public int SchemaVersion { get; init; } = TelemetrySchema.Version;
    public string BuildId { get; init; } = "";
    public string Queue { get; init; } = "";
    public string Pool { get; init; } = "";
    public string Machine { get; init; } = "";
    public string Stage { get; init; } = "";
    public string? Configuration { get; init; }
    public required string Project { get; init; }
    public required double LinePercent { get; init; }
    public required double BranchPercent { get; init; }
    public required IReadOnlyList<string> UncoveredLines { get; init; }
    public required IReadOnlyList<string> PartlyCoveredBranches { get; init; }
    public DateTimeOffset Time { get; init; }
    public string? Sha { get; init; }
    public int? PullRequest { get; init; }
}
