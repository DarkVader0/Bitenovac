using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Bitenovac.RemoteBuildTool.Bundles;

/// <summary>
/// A project's published output, and the version it is released at, as a member of a bundle.
/// </summary>
/// <param name="Project">The project's name.</param>
/// <param name="Version">The project's <c>VersionPrefix</c>.</param>
/// <param name="OutputDirectory">The folder the project was published into.</param>
/// <param name="FileName">The name the project's executable has in the bundle; its own name when <see langword="null"/>.</param>
internal sealed record BundleMember(string Project, string Version, string OutputDirectory, string? FileName = null);

/// <summary>
/// What a bundle holds besides its projects: the folder its projects go into, and the repository files
/// it carries at their own paths.
/// </summary>
/// <param name="Destination">The folder, inside the bundle, that the published files of its projects go into.</param>
/// <param name="Files">Repository files the bundle carries, relative to the repository root.</param>
internal sealed record BundleDefinition(string Destination, IReadOnlyList<string> Files);

/// <summary>
/// Builds the release bundles of a drop. A bundle is a <c>.tar.gz</c> named <c>bitenovac-&lt;name&gt;-&lt;version&gt;</c>,
/// with a SHA-256 file beside it, holding the published output of every project that declares it,
/// and the repository files its definition lists.
/// </summary>
internal static class ReleaseBundles
{
    /// <summary>
    /// The file, at the repository root, that defines the bundles.
    /// </summary>
    public const string DefinitionsFileName = "bundles.json";

    private const string SymbolExtension = ".pdb";

    /// <summary>
    /// Reads the bundle definitions from <paramref name="repositoryRoot"/>.
    /// </summary>
    /// <param name="repositoryRoot">The repository.</param>
    /// <returns>The definitions by bundle name; none when the file does not exist.</returns>
    /// <exception cref="JsonException">The file is not valid JSON.</exception>
    public static IReadOnlyDictionary<string, BundleDefinition> Read(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, DefinitionsFileName);
        if (!File.Exists(path))
            return new Dictionary<string, BundleDefinition>();

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.EnumerateObject().ToDictionary(
            bundle => bundle.Name,
            bundle => new BundleDefinition(
                bundle.Value.GetProperty("destination").GetString()!,
                bundle.Value.GetProperty("files").EnumerateArray().Select(file => file.GetString()!).ToList()));
    }

    /// <summary>
    /// Builds the bundle <paramref name="name"/> into <paramref name="outputDirectory"/>.
    /// </summary>
    /// <param name="name">The bundle's name, such as <c>runner</c>.</param>
    /// <param name="definition">What the bundle holds besides its projects.</param>
    /// <param name="members">The projects that declare the bundle.</param>
    /// <param name="repositoryRoot">The repository the bundle's files are read from.</param>
    /// <param name="outputDirectory">The folder the archive and its checksum are written to.</param>
    /// <returns>The archive's path.</returns>
    /// <exception cref="InvalidOperationException">
    /// No project declares the bundle, its projects do not share one version, or one of its files does not exist.
    /// </exception>
    public static string Build(
        string name, BundleDefinition definition, IReadOnlyList<BundleMember> members, string repositoryRoot, string outputDirectory)
    {
        if (members.Count == 0)
            throw new InvalidOperationException($"bundle {name} has no projects.");

        var unversioned = members.FirstOrDefault(member => string.IsNullOrEmpty(member.Version));
        if (unversioned is not null)
            throw new InvalidOperationException($"{unversioned.Project} declares no VersionPrefix, so bundle {name} has no version.");

        var version = members[0].Version;
        var mismatch = members.FirstOrDefault(member => member.Version != version);
        if (mismatch is not null)
            throw new InvalidOperationException(
                $"bundle {name} mixes versions: {members[0].Project} is {version}, {mismatch.Project} is {mismatch.Version}.");

        var stage = Path.Combine(Path.GetTempPath(), $"bitenovac-bundle-{Guid.NewGuid():N}");
        try
        {
            foreach (var member in members)
                CopyPublished(member, Path.Combine(stage, definition.Destination));

            foreach (var file in definition.Files)
                CopyRepositoryFile(repositoryRoot, file, stage);

            var archive = Path.Combine(outputDirectory, $"bitenovac-{name}-{version}.tar.gz");
            WriteArchive(stage, archive);
            WriteChecksum(archive);
            return archive;
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, recursive: true);
        }
    }

    private static void CopyPublished(BundleMember member, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(member.OutputDirectory))
        {
            if (!string.Equals(Path.GetExtension(file), SymbolExtension, StringComparison.OrdinalIgnoreCase))
                File.Copy(file, Path.Combine(destination, NameInBundle(member, file)), overwrite: true);
        }
    }

    private static string NameInBundle(BundleMember member, string file)
    {
        var name = Path.GetFileName(file);
        return member.FileName is not null && name == member.Project ? member.FileName : name;
    }

    private static void CopyRepositoryFile(string repositoryRoot, string relativePath, string stage)
    {
        var source = Path.Combine(repositoryRoot, relativePath);
        if (!File.Exists(source))
            throw new InvalidOperationException($"bundle file {relativePath} does not exist.");

        var target = Path.Combine(stage, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    private static void WriteArchive(string stage, string archive)
    {
        using var file = File.Create(archive);
        using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.SmallestSize);
        System.Formats.Tar.TarFile.CreateFromDirectory(stage, gzip, includeBaseDirectory: false);
    }

    private static void WriteChecksum(string archive)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(archive)));
        File.WriteAllText($"{archive}.sha256", $"{digest}  {Path.GetFileName(archive)}\n", Encoding.UTF8);
    }
}
