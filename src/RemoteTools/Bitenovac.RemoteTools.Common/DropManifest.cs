using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Bitenovac.RemoteTools;

/// <summary>
/// Represents one thing a drop holds that can be deployed.
/// </summary>
/// <param name="Kind"><c>app</c> for a published application, <c>package</c> for a NuGet package.</param>
/// <param name="Name">The application's name, or the package's id.</param>
/// <param name="Path">Where it is in the drop, with forward slashes: a directory for an app, a file for a package.</param>
/// <param name="Version">The package's version; <see langword="null"/> for an app, which carries the drop's.</param>
/// <param name="Sha256">
/// The SHA-256 of the package file; for an app, of its files, each as its path, a tab and its own
/// SHA-256 on a line, in path order. It says the files arrived whole. It differs between any two
/// builds from different commits, since every assembly names the commit it was built from.
/// </param>
/// <param name="Fingerprint">
/// The fingerprint of the project that made the artifact, which changes only when what the project
/// is built from does; <see langword="null"/> when the release could not tell which project that was.
/// </param>
internal sealed record DropArtifact(string Kind, string Name, string Path, string? Version, string Sha256, string? Fingerprint = null)
{
    /// <summary>
    /// The kind of a published application.
    /// </summary>
    public const string App = "app";

    /// <summary>
    /// The kind of a NuGet package.
    /// </summary>
    public const string Package = "package";

    /// <summary>
    /// The kind of a runner bundle: the setup that installs the RemoteBuildTool tools on a runner.
    /// </summary>
    public const string Runner = "runner";

    /// <summary>
    /// The kind of a release bundle in <c>bundles/</c>, named <c>bitenovac-&lt;name&gt;-&lt;version&gt;.tar.gz</c>.
    /// Its name is the bundle's name, such as <c>runner</c> or <c>deploy</c>.
    /// </summary>
    public const string Bundle = "bundle";
}

/// <summary>
/// Represents what a release drop holds, written into the drop as <c>manifest.json</c> by the release
/// that made it and read by whatever deploys from it.
/// </summary>
/// <param name="SchemaVersion">The version of this file's shape.</param>
/// <param name="Version">The drop's name, such as <c>2026.10.07.001</c>.</param>
/// <param name="Sha">The commit the drop was built from, when known.</param>
/// <param name="BuildId">The build that made the drop, when known.</param>
/// <param name="Created">When the drop was made.</param>
/// <param name="Artifacts">What the drop holds, by path.</param>
internal sealed record DropManifest(
    int SchemaVersion,
    string Version,
    string? Sha,
    string? BuildId,
    DateTimeOffset Created,
    IReadOnlyList<DropArtifact> Artifacts)
{
    /// <summary>
    /// The manifest's file name, at the root of the drop.
    /// </summary>
    public const string FileName = "manifest.json";

    /// <summary>
    /// The version of the manifest's shape this code writes.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    private const string AppsDirectory = "apps";
    private const string PackagesDirectory = "packages";
    private const string RunnerDirectory = "runner";
    private const string RunnerBundlePrefix = "bitenovac-runner-";
    private const string RunnerBundleSuffix = ".tar.gz";
    private const string RunnerName = "bitenovac-runner";
    private const string BundlesDirectory = "bundles";

    private static readonly Regex BundleFile = new(@"^bitenovac-(?<name>[^-]+)-(?<version>.+)\.tar\.gz$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Describes what a drop directory holds: every directory under <c>apps/</c> as an app, every
    /// <c>.nupkg</c> under <c>packages/</c> as a package, every <c>bitenovac-runner-*.tar.gz</c> under
    /// <c>runner/</c> as a runner bundle, and every <c>bitenovac-&lt;name&gt;-&lt;version&gt;.tar.gz</c> under
    /// <c>bundles/</c> as a bundle named <c>&lt;name&gt;</c>. Symbol packages are left out.
    /// </summary>
    /// <param name="dropDirectory">The drop, complete but for its manifest.</param>
    /// <param name="version">The drop's name.</param>
    /// <param name="sha">The commit the drop was built from, when known.</param>
    /// <param name="buildId">The build that made the drop, when known.</param>
    /// <param name="created">When the drop was made.</param>
    /// <param name="fingerprints">The fingerprint of the project behind each artifact, by the artifact's name, where known.</param>
    /// <returns>The manifest.</returns>
    /// <exception cref="InvalidOperationException">A package carries no readable id and version.</exception>
    public static DropManifest Describe(
        string dropDirectory, string version, string? sha, string? buildId, DateTimeOffset created, IReadOnlyDictionary<string, string>? fingerprints = null)
    {
        fingerprints ??= new Dictionary<string, string>();

        var apps = Subdirectories(Path.Combine(dropDirectory, AppsDirectory))
            .Select(app => Path.GetFileName(app))
            .Select(app => new DropArtifact(
                DropArtifact.App, app, $"{AppsDirectory}/{app}", null, DirectoryDigest(Path.Combine(dropDirectory, AppsDirectory, app)), fingerprints.GetValueOrDefault(app)));

        var packagesDirectory = Path.Combine(dropDirectory, PackagesDirectory);
        var packages = (Directory.Exists(packagesDirectory) ? Directory.EnumerateFiles(packagesDirectory, "*.nupkg") : [])
            .Select(package =>
            {
                var (id, packageVersion) = PackageIdentity(package);
                return new DropArtifact(
                    DropArtifact.Package, id, $"{PackagesDirectory}/{Path.GetFileName(package)}", packageVersion, FileDigest(package), fingerprints.GetValueOrDefault(id));
            });

        var runners = RunnerBundles(dropDirectory)
            .Select(bundle => new DropArtifact(
                DropArtifact.Runner, RunnerName, $"{RunnerDirectory}/{Path.GetFileName(bundle)}", RunnerVersion(bundle), FileDigest(bundle)));

        var bundles = ReleaseBundles(dropDirectory)
            .Select(bundle => new DropArtifact(
                DropArtifact.Bundle, bundle.Name, $"{BundlesDirectory}/{bundle.File}", bundle.Version, FileDigest(Path.Combine(dropDirectory, BundlesDirectory, bundle.File))));

        return new DropManifest(
            CurrentSchemaVersion,
            version,
            sha,
            buildId,
            created,
            [.. apps.Concat(packages).Concat(runners).Concat(bundles).OrderBy(artifact => artifact.Path, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Reads the manifest of a drop as it is, and describes it again with the artifacts the drop holds
    /// now, such as a runner bundle that was made after the release. The drop's version, commit, build
    /// and date stay as they were; an artifact keeps the fingerprint the manifest gave it.
    /// </summary>
    /// <param name="dropDirectory">The drop.</param>
    /// <returns>The refreshed manifest.</returns>
    /// <exception cref="InvalidOperationException">The drop has no manifest, or a package carries no readable id and version.</exception>
    public static DropManifest Refresh(string dropDirectory)
    {
        var existing = Read(dropDirectory);
        var fingerprints = existing.Artifacts
            .Where(artifact => artifact.Fingerprint is not null)
            .ToDictionary(artifact => artifact.Name, artifact => artifact.Fingerprint!, StringComparer.Ordinal);

        return Describe(dropDirectory, existing.Version, existing.Sha, existing.BuildId, existing.Created, fingerprints);
    }

    /// <summary>
    /// Reads the manifest of the drop at <paramref name="dropDirectory"/>.
    /// </summary>
    /// <param name="dropDirectory">The drop.</param>
    /// <returns>The manifest.</returns>
    /// <exception cref="InvalidOperationException">
    /// The drop has no manifest, it is malformed, or it was written in a shape this code does not know.
    /// </exception>
    public static DropManifest Read(string dropDirectory)
    {
        var path = Path.Combine(dropDirectory, FileName);
        if (!File.Exists(path))
            throw new InvalidOperationException($"{path} does not exist; the drop was made by a release that wrote no manifest.");

        var manifest = JsonFile.Deserialize(File.ReadAllText(path), path, DropManifestJsonContext.Default.DropManifest);
        if (manifest.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidOperationException($"{path} has schema version {manifest.SchemaVersion}; this tool reads version {CurrentSchemaVersion}.");

        return manifest;
    }

    /// <summary>
    /// Writes the manifest into the drop at <paramref name="dropDirectory"/>.
    /// </summary>
    /// <param name="dropDirectory">The drop.</param>
    /// <returns>The manifest's path.</returns>
    public string Write(string dropDirectory)
    {
        var path = Path.Combine(dropDirectory, FileName);
        JsonFile.Save(path, this, DropManifestJsonContext.Default.DropManifest);
        return path;
    }

    private static IEnumerable<string> Subdirectories(string directory) =>
        Directory.Exists(directory) ? Directory.EnumerateDirectories(directory) : [];

    private static string FileDigest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string DirectoryDigest(string directory)
    {
        var lines = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => (Path: System.IO.Path.GetRelativePath(directory, file).Replace('\\', '/'), File: file))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .Select(file => $"{file.Path}\t{FileDigest(file.File)}\n");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines))));
    }

    private static IEnumerable<string> RunnerBundles(string dropDirectory)
    {
        var directory = Path.Combine(dropDirectory, RunnerDirectory);
        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, $"{RunnerBundlePrefix}*{RunnerBundleSuffix}").OrderBy(file => file, StringComparer.Ordinal)
            : [];
    }

    private static IEnumerable<(string File, string Name, string Version)> ReleaseBundles(string dropDirectory)
    {
        var directory = Path.Combine(dropDirectory, BundlesDirectory);
        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "bitenovac-*.tar.gz")
                .Select(file => (File: Path.GetFileName(file), Match: BundleFile.Match(Path.GetFileName(file))))
                .Where(bundle => bundle.Match.Success)
                .Select(bundle => (bundle.File, Name: bundle.Match.Groups["name"].Value, Version: bundle.Match.Groups["version"].Value))
                .OrderBy(bundle => bundle.File, StringComparer.Ordinal)
            : [];
    }

    private static string RunnerVersion(string bundle)
    {
        var name = Path.GetFileName(bundle);
        return name[RunnerBundlePrefix.Length..^RunnerBundleSuffix.Length];
    }

    // A package says who it is in the .nuspec at its root; its file name cannot be split into id
    // and version reliably, as both may contain dots.
    private static (string Id, string Version) PackageIdentity(string package)
    {
        using var archive = ZipFile.OpenRead(package);
        var nuspec = archive.Entries.FirstOrDefault(entry => !entry.FullName.Contains('/') && entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"{package} holds no .nuspec.");

        using var stream = nuspec.Open();
        var metadata = XDocument.Load(stream).Elements().Elements().FirstOrDefault(element => element.Name.LocalName == "metadata");
        var id = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "id")?.Value;
        var version = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "version")?.Value;
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException($"{package} does not name its id and version.");

        return (id, version);
    }
}

/// <summary>
/// Provides the generated serialization of <see cref="DropManifest"/>.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(DropManifest))]
internal sealed partial class DropManifestJsonContext : JsonSerializerContext;
