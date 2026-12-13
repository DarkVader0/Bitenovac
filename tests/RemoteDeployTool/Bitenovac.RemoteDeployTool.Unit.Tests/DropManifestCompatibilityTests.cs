namespace Bitenovac.RemoteDeployTool.Unit.Tests;

public sealed class DropManifestCompatibilityTests
{
    private const string Expected = """
        {
          "schemaVersion": 1,
          "version": "2026.12.12.007",
          "sha": "0123456789abcdef0123456789abcdef01234567",
          "buildId": "16473829-1",
          "created": "2026-12-12T22:00:00+00:00",
          "artifacts": [
            {
              "kind": "app",
              "name": "Web",
              "path": "apps/Web",
              "version": null,
              "sha256": "abc",
              "fingerprint": "fingerprint"
            }
          ]
        }
        """;

    [Fact]
    public void Write_ShouldKeepTheSchemaOneShape_ForDropsThatOlderToolsRead()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var manifest = Manifest();

        // Act
        var path = manifest.Write(directory.Path);

        // Assert
        Assert.Equal(Lines(Expected), Lines(File.ReadAllText(path)));
    }

    [Fact]
    public void Read_ShouldReadAManifestWrittenByTheCurrentRelease()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        File.WriteAllText(Path.Combine(directory.Path, DropManifest.FileName), Expected);

        // Act
        var manifest = DropManifest.Read(directory.Path);

        // Assert
        Assert.Equal(DropManifest.CurrentSchemaVersion, manifest.SchemaVersion);
        Assert.Equal("2026.12.12.007", manifest.Version);
        Assert.Equal(["Web"], manifest.Artifacts.Select(artifact => artifact.Name));
    }

    private static string Lines(string text) => text.Replace("\r\n", "\n").TrimEnd('\n');

    private static DropManifest Manifest() => new(
        DropManifest.CurrentSchemaVersion,
        "2026.12.12.007",
        "0123456789abcdef0123456789abcdef01234567",
        "16473829-1",
        new DateTimeOffset(2026, 12, 12, 22, 0, 0, TimeSpan.Zero),
        [new DropArtifact(DropArtifact.App, "Web", "apps/Web", null, "abc", "fingerprint")]);
}
