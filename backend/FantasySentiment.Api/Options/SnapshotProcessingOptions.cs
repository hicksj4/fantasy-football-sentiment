namespace FantasySentiment.Api.Options;

public sealed class SnapshotProcessingOptions
{
    public string DefaultSnapshotKey { get; set; } = "bluesky";
    public bool ProcessOnStartup { get; set; }
    public string FixtureDirectory { get; set; } = "SeedData/Snapshots";
}
