using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Bitenovac.RemoteBuildTool.Release;

namespace Bitenovac.RemoteBuildTool.Unit.Tests;

public sealed class ReleaseBundlesTests
{
    [Fact]
    public void Read_ShouldReturnNothing_WhenTheDefinitionsFileDoesNotExist()
    {
        // Arrange
        using var directory = TestFactory.Directory();

        // Act
        var definitions = ReleaseBundles.Read(directory.Path);

        // Assert
        Assert.Empty(definitions);
    }

    [Fact]
    public void Read_ShouldReadTheDestinationAndFilesOfEveryBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        File.WriteAllText(directory.Combine(ReleaseBundles.DefinitionsFileName), """
            {
              "runner": { "destination": "runner/tools", "files": ["global.json"] },
              "deploy": { "destination": "runner/deploy-tools", "files": [] }
            }
            """);

        // Act
        var definitions = ReleaseBundles.Read(directory.Path);

        // Assert
        Assert.Equal("runner/tools", definitions["runner"].Destination);
        Assert.Equal(["global.json"], definitions["runner"].Files);
        Assert.Equal("runner/deploy-tools", definitions["deploy"].Destination);
        Assert.Empty(definitions["deploy"].Files);
    }

    [Fact]
    public void Build_ShouldPackPublishedFilesAndRepositoryFilesUnderTheirPaths_WithoutSymbols()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var repository = directory.Combine("repository");
        Directory.CreateDirectory(repository);
        File.WriteAllText(Path.Combine(repository, "global.json"), "{}");
        var output = Directory.CreateDirectory(directory.Combine("output")).FullName;
        var published = Published(directory, "App", "App", "library.so", "App.pdb");

        // Act
        var archive = ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", ["global.json"]), [new BundleMember("App", "2.0.0", published)], repository, output);

        // Assert
        Assert.Equal(["global.json", "runner/tools/App", "runner/tools/library.so"], Entries(archive).Order());
    }

    [Fact]
    public void Build_ShouldNameTheArchiveAfterTheBundleAndItsVersion()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = Directory.CreateDirectory(directory.Combine("output")).FullName;
        var published = Published(directory, "App", "App");

        // Act
        var archive = ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", []), [new BundleMember("App", "2.0.0", published)], directory.Path, output);

        // Assert
        Assert.Equal("bitenovac-runner-2.0.0.tar.gz", Path.GetFileName(archive));
    }

    [Fact]
    public void Build_ShouldRenameTheProjectsExecutable_WhenItNamesAFileName()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = Directory.CreateDirectory(directory.Combine("output")).FullName;
        var published = Published(directory, "App", "App", "library.so");

        // Act
        var archive = ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", []), [new BundleMember("App", "2.0.0", published, "app")], directory.Path, output);

        // Assert
        Assert.Equal(["runner/tools/app", "runner/tools/library.so"], Entries(archive).Order());
    }

    [Fact]
    public void Build_ShouldWriteTheSha256OfTheArchive_InTheFormatSha256sumReads()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = Directory.CreateDirectory(directory.Combine("output")).FullName;
        var published = Published(directory, "App", "App");

        // Act
        var archive = ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", []), [new BundleMember("App", "2.0.0", published)], directory.Path, output);

        // Assert
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(archive)));
        Assert.Equal($"{digest}  bitenovac-runner-2.0.0.tar.gz\n", File.ReadAllText($"{archive}.sha256", Encoding.UTF8));
    }

    [Fact]
    public void Build_ShouldThrow_WhenNoProjectDeclaresTheBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();

        // Act
        var act = () => ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", []), [], directory.Path, directory.Path);

        // Assert
        var error = Assert.Throws<InvalidOperationException>(act);
        Assert.Equal("bundle runner has no projects.", error.Message);
    }

    [Fact]
    public void Build_ShouldThrow_WhenAProjectHasNoVersion()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var published = Published(directory, "App", "App");

        // Act
        var act = () => ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", []), [new BundleMember("App", "", published)], directory.Path, directory.Path);

        // Assert
        var error = Assert.Throws<InvalidOperationException>(act);
        Assert.Equal("App declares no VersionPrefix, so bundle runner has no version.", error.Message);
    }

    [Fact]
    public void Build_ShouldThrow_WhenProjectsOfOneBundleDisagreeOnTheirVersion()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var first = Published(directory, "App", "App");
        var second = Published(directory, "Service", "Service");

        // Act
        var act = () => ReleaseBundles.Build(
            "runner", new BundleDefinition("runner/tools", []), [new BundleMember("App", "2.0.0", first), new BundleMember("Service", "2.0.1", second)], directory.Path, directory.Path);

        // Assert
        var error = Assert.Throws<InvalidOperationException>(act);
        Assert.Equal("bundle runner mixes versions: App is 2.0.0, Service is 2.0.1.", error.Message);
    }

    [Fact]
    public void Build_ShouldThrow_WhenABundleFileDoesNotExist()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var published = Published(directory, "App", "App");
        var output = Directory.CreateDirectory(directory.Combine("output")).FullName;

        // Act
        var act = () => ReleaseBundles.Build("runner", new BundleDefinition("runner/tools", ["missing.sh"]), [new BundleMember("App", "2.0.0", published)], directory.Path, output);

        // Assert
        var error = Assert.Throws<InvalidOperationException>(act);
        Assert.Equal("bundle file missing.sh does not exist.", error.Message);
    }

    private static string Published(TemporaryDirectory directory, string project, params string[] files)
    {
        var folder = Directory.CreateDirectory(directory.Combine($"{project}-{Guid.NewGuid():N}")).FullName;
        foreach (var file in files)
            File.WriteAllText(Path.Combine(folder, file), "content");
        return folder;
    }

    private static List<string> Entries(string archive)
    {
        var names = new List<string>();
        using var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        using var reader = new TarReader(stream);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is TarEntryType.RegularFile)
                names.Add(entry.Name);
        }

        return names;
    }
}
