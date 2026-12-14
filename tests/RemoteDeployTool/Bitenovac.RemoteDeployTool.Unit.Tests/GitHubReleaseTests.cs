using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Bitenovac.RemoteDeployTool.Unit.Tests;

public sealed class GitHubReleaseTests
{
    private static readonly string Digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("bundle")));
    private static readonly string DeployDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("deploy")));

    [Fact]
    public async Task RunAsync_ShouldReleaseTheBundleAndItsChecksum_WhenTheTagIsFree()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        var github = new FakeGitHub();
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(github), output.Pipeline, TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            [("GET", "https://api.github.com/repos/owner/repo/releases/tags/bitenovac-runner-1.4.0"),
             ("POST", "https://api.github.com/repos/owner/repo/releases"),
             ("POST", "https://uploads.test/assets?name=bitenovac-runner-1.4.0.tar.gz"),
             ("POST", "https://uploads.test/assets?name=bitenovac-runner-1.4.0.tar.gz.sha256")],
            github.Requests.Select(request => (request.Method, request.Url)));
        Assert.Contains("\"target_commitish\":\"abc1234def\"", github.Requests[1].Body, StringComparison.Ordinal);
        Assert.Equal($"{Digest}  bitenovac-runner-1.4.0.tar.gz\n", github.Requests[3].Body);
        Assert.Contains("Released bitenovac-runner-1.4.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldRecordTheRelease_WhenALedgerIsKept()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        var ledger = directory.Combine("ledger");

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(ledger), TimeProvider.System, "runner");

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("2026.10.07.001", new Ledger(ledger).LastSucceeded("github:owner/repo", "runner")?.Drop);
    }

    [Fact]
    public async Task RunAsync_ShouldFailWithoutReleasing_WhenTheTagIsAlreadyReleased()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        var github = new FakeGitHub(tagStatus: HttpStatusCode.OK);
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(github), output.Pipeline, TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Single(github.Requests);
        Assert.Contains("bitenovac-runner-1.4.0 is already released", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldFail_WhenGitHubCannotSayWhetherTheTagIsReleased()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub(tagStatus: HttpStatusCode.InternalServerError)), output.Pipeline, TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("could not check whether bitenovac-runner-1.4.0 is released: HTTP 500.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldFailAndRecordIt_WhenGitHubRefusesTheRelease()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        var ledger = directory.Combine("ledger");
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub(releaseStatus: HttpStatusCode.UnprocessableEntity)), output.Pipeline, TestFactory.Options(ledger), TimeProvider.System, "runner");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("422", output.Error, StringComparison.Ordinal);
        Assert.Null(new Ledger(ledger).LastSucceeded("github:owner/repo", "runner"));
    }

    [Fact]
    public async Task RunAsync_ShouldThrow_WhenTheBundleNoLongerMatchesTheManifest()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);
        TestFactory.WriteFile(Path.Combine(drop, "bundles", "bitenovac-runner-1.4.0.tar.gz"), "changed");

        // Act
        var act = () => GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Contains("does not match the SHA-256", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldThrow_WhenTheDropHasNoRunnerBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory, bundle: false);

        // Act
        var act = () => GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Contains("has no runner bundle", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldThrow_WhenTheDropNamesNoCommit()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory, sha: null);

        // Act
        var act = () => GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(), TimeProvider.System, "runner");

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Contains("does not name the commit", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldReleaseTheNamedBundleUnderItsName_WhenABundleIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseDeployBundle(directory);
        var github = new FakeGitHub();
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(github), output.Pipeline, TestFactory.Options(), TimeProvider.System, "deploy");

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            [("GET", "https://api.github.com/repos/owner/repo/releases/tags/bitenovac-deploy-1.0.0"),
             ("POST", "https://api.github.com/repos/owner/repo/releases"),
             ("POST", "https://uploads.test/assets?name=bitenovac-deploy-1.0.0.tar.gz"),
             ("POST", "https://uploads.test/assets?name=bitenovac-deploy-1.0.0.tar.gz.sha256")],
            github.Requests.Select(request => (request.Method, request.Url)));
        Assert.Contains("\"name\":\"bitenovac-deploy-1.0.0\"", github.Requests[1].Body, StringComparison.Ordinal);
        Assert.Contains("The deploy bundle 1.0.0, built in Official drop 2026.10.07.001.", github.Requests[1].Body, StringComparison.Ordinal);
        Assert.Equal($"{DeployDigest}  bitenovac-deploy-1.0.0.tar.gz\n", github.Requests[3].Body);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ShouldRecordTheNamedBundle_WhenALedgerIsKept()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseDeployBundle(directory);
        var ledger = directory.Combine("ledger");

        // Act
        var exitCode = await GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(ledger), TimeProvider.System, "deploy");

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("2026.10.07.001", new Ledger(ledger).LastSucceeded("github:owner/repo", "deploy")?.Drop);
    }

    [Fact]
    public async Task RunAsync_ShouldThrow_WhenTheDropHasNoNamedBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = Release(directory);

        // Act
        var act = () => GitHubRelease.RunAsync(drop, "owner/repo", "token", new HttpClient(new FakeGitHub()), TestFactory.Silence(), TestFactory.Options(), TimeProvider.System, "deploy");

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(act);
        Assert.Contains("has no deploy bundle", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldReleaseTheNamedBundleOfTheNamedDrop_WhenTheCommandNamesBoth()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        ReleaseDeployBundle(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "deploy", "--drop", "2026.10.07.001"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldReleaseTheNamedBundleOfTheNewestDrop_WhenTheCommandNamesOnlyTheBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        ReleaseDeployBundle(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "deploy"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldFailWithTheProblem_WhenTheDropHasNoRunnerBundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Release(directory, bundle: false);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "runner", "--drop", "2026.10.07.001"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("has no runner bundle", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldReleaseTheNewestDrop_WhenTheCommandNamesNone()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Release(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "runner"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-runner-1.4.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldReleaseTheNamedDrop_WhenTheCommandNamesIt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Release(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "runner", "--drop", "2026.10.07.001"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-runner-1.4.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldFailNamingTheVariables_WhenTheRepositoryIsNotSet()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Release(directory);
        var output = new CapturedOutput();
        var read = (string name) => name switch
        {
            "REMOTEDEPLOYTOOL_DROP_ROOT" => directory.Path,
            "GITHUB_TOKEN" => "token",
            _ => null,
        };

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "runner"], output.Pipeline, read);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("GITHUB_TOKEN and GITHUB_REPOSITORY must be set", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldFailNamingTheVariables_WhenTheTokenIsNotSet()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Release(directory);
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["release-bundle", "runner"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("GITHUB_TOKEN and GITHUB_REPOSITORY must be set", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAllAsync_ShouldReleaseEveryBundle_WhenNoneIsReleased()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseBothBundles(directory);
        var github = new FakeGitHub();
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAllAsync(drop, "owner/repo", "token", () => new HttpClient(github), output.Pipeline, TestFactory.Options(), TimeProvider.System);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-runner-1.4.0.", output.Out, StringComparison.Ordinal);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAllAsync_ShouldReleaseOnlyTheBundleWithoutARelease_WhenTheOtherIsReleased()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseBothBundles(directory);
        var github = new FakeGitHub(releasedTag: "bitenovac-runner-1.4.0");
        var output = new CapturedOutput();

        // Act
        var exitCode = await GitHubRelease.RunAllAsync(drop, "owner/repo", "token", () => new HttpClient(github), output.Pipeline, TestFactory.Options(), TimeProvider.System);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("bitenovac-runner-1.4.0 is already released.", output.Out, StringComparison.Ordinal);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(github.Requests, request => request.Url.EndsWith("name=bitenovac-runner-1.4.0.tar.gz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAllAsync_ShouldReleaseNothingAndSucceed_WhenEveryBundleIsReleased()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseBothBundles(directory);
        var github = new FakeGitHub(tagStatus: HttpStatusCode.OK);
        var ledger = directory.Combine("ledger");

        // Act
        var exitCode = await GitHubRelease.RunAllAsync(drop, "owner/repo", "token", () => new HttpClient(github), TestFactory.Silence(), TestFactory.Options(ledger), TimeProvider.System);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.All(github.Requests, request => Assert.Equal("GET", request.Method));
        Assert.Null(new Ledger(ledger).LastSucceeded("github:owner/repo", "runner"));
    }

    [Fact]
    public async Task RunAllAsync_ShouldFail_WhenGitHubRefusesARelease()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = ReleaseBothBundles(directory);
        var github = new FakeGitHub(releaseStatus: HttpStatusCode.UnprocessableEntity);

        // Act
        var exitCode = await GitHubRelease.RunAllAsync(drop, "owner/repo", "token", () => new HttpClient(github), TestFactory.Silence(), TestFactory.Options(), TimeProvider.System);

        // Assert
        Assert.Equal(1, exitCode);
    }

    [Fact]
    public void Run_ShouldReleaseEveryBundleOfTheNewestDrop_WhenTheCommandNamesNoDrop()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        ReleaseBothBundles(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundles"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-runner-1.4.0.", output.Out, StringComparison.Ordinal);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldReleaseEveryBundleOfTheNamedDrop_WhenTheCommandNamesIt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        ReleaseBothBundles(directory);
        var output = new CapturedOutput();
        var services = new DeployServices { Http = () => new HttpClient(new FakeGitHub()) };

        // Act
        var exitCode = CommandLine.Run(["release-bundles", "--drop", "2026.10.07.001"], output.Pipeline, Credentials(directory.Path), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("Released bitenovac-deploy-1.0.0.", output.Out, StringComparison.Ordinal);
    }

    private static string ReleaseBothBundles(TemporaryDirectory directory)
    {
        var drop = directory.Combine("2026.10.07.001");
        System.IO.Directory.CreateDirectory(drop);
        TestFactory.WriteFile(Path.Combine(drop, "bundles", "bitenovac-runner-1.4.0.tar.gz"), "bundle");
        TestFactory.WriteFile(Path.Combine(drop, "bundles", "bitenovac-deploy-1.0.0.tar.gz"), "deploy");

        DropManifest.Describe(drop, "2026.10.07.001", "abc1234def", "100-1", TestFactory.Created).Write(drop);
        return drop;
    }

    private static string Release(TemporaryDirectory directory, string? sha = "abc1234def", bool bundle = true)
    {
        var drop = directory.Combine("2026.10.07.001");
        System.IO.Directory.CreateDirectory(drop);
        if (bundle)
            TestFactory.WriteFile(Path.Combine(drop, "bundles", "bitenovac-runner-1.4.0.tar.gz"), "bundle");

        DropManifest.Describe(drop, "2026.10.07.001", sha, "100-1", TestFactory.Created).Write(drop);
        return drop;
    }

    private static string ReleaseDeployBundle(TemporaryDirectory directory)
    {
        var drop = directory.Combine("2026.10.07.001");
        System.IO.Directory.CreateDirectory(drop);
        TestFactory.WriteFile(Path.Combine(drop, "bundles", "bitenovac-deploy-1.0.0.tar.gz"), "deploy");

        DropManifest.Describe(drop, "2026.10.07.001", "abc1234def", "100-1", TestFactory.Created).Write(drop);
        return drop;
    }

    private static Func<string, string?> Credentials(string dropRoot) => name => name switch
    {
        "REMOTEDEPLOYTOOL_DROP_ROOT" => dropRoot,
        "GITHUB_TOKEN" => "token",
        "GITHUB_REPOSITORY" => "owner/repo",
        _ => null,
    };

    private sealed class FakeGitHub(HttpStatusCode tagStatus = HttpStatusCode.NotFound, HttpStatusCode releaseStatus = HttpStatusCode.Created, string releasedTag = "none") : HttpMessageHandler
    {
        public List<(string Method, string Url, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method.Method, request.RequestUri!.ToString(), body));

            if (request.Method == HttpMethod.Get)
                return Respond(request.RequestUri!.ToString().EndsWith($"/tags/{releasedTag}", StringComparison.Ordinal) ? HttpStatusCode.OK : tagStatus, "{}");

            if (request.RequestUri!.Host == "api.github.com")
                return Respond(releaseStatus, "{\"upload_url\":\"https://uploads.test/assets{?name,label}\"}");

            return Respond(HttpStatusCode.Created, "{}");
        }

        private static HttpResponseMessage Respond(HttpStatusCode status, string content) =>
            new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}
