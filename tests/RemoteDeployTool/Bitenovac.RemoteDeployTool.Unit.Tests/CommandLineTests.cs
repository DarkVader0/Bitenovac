namespace Bitenovac.RemoteDeployTool.Unit.Tests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_ShouldRefreshTheManifestWithTheRunnerBundle_WhenAskedFor(bool named)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var drop = TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.App("Web", "aaa")));
        TestFactory.WriteFile(Path.Combine(drop, "apps", "Web", "index.html"), "<html/>");
        TestFactory.WriteFile(Path.Combine(drop, "runner", "bitenovac-runner-1.4.0.tar.gz"), "bundle");
        var output = new CapturedOutput();
        string[] arguments = named ? ["manifest", "--drop", "2026.10.07.001"] : ["manifest"];

        // Act
        var exitCode = CommandLine.Run(arguments, output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            [("app", "Web"), ("runner", "bitenovac-runner")],
            DropManifest.Read(drop).Artifacts.Select(artifact => (artifact.Kind, artifact.Name)));
        Assert.Contains("Refreshed the manifest of 2026.10.07.001.", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldPrintTheUsageAndFail_WhenNoCommandIsGiven()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run([], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("remotedeploytool changes <from> [to]", output.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Run_ShouldPrintTheUsage_WhenHelpIsAskedFor(string argument)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run([argument], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("REMOTEDEPLOYTOOL_DROP_ROOT", output.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_ShouldPrintTheToolsVersion_WhenAskedForIt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["--version"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(ProductVersion.Of(typeof(CommandLine).Assembly), output.Out.Trim());
    }

    [Theory]
    [InlineData("drops", "x")]
    [InlineData("drops", "x", "y")]
    [InlineData("drops", "x", "y", "z")]
    [InlineData("drops", "x", "y", "z", "w")]
    [InlineData("status", "x")]
    [InlineData("status", "x", "y")]
    [InlineData("status", "x", "y", "z")]
    [InlineData("status", "x", "y", "z", "w")]
    [InlineData("show", "x", "y")]
    [InlineData("show", "x", "y", "z")]
    [InlineData("show", "x", "y", "z", "w")]
    [InlineData("changes")]
    [InlineData("changes", "x", "y", "z")]
    [InlineData("changes", "x", "y", "z", "w")]
    [InlineData("pending")]
    [InlineData("pending", "x", "y")]
    [InlineData("pending", "x", "y", "z")]
    [InlineData("pending", "x", "y", "z", "w")]
    [InlineData("auto", "x", "y")]
    [InlineData("auto", "x", "y", "z")]
    [InlineData("auto", "x", "y", "z", "w")]
    [InlineData("manifest", "x")]
    [InlineData("manifest", "x", "y", "z")]
    [InlineData("manifest", "x", "y", "z", "w")]
    [InlineData("manifest", "x", "y")]
    [InlineData("github-release", "x")]
    [InlineData("github-release", "x", "y", "z")]
    [InlineData("github-release", "x", "y", "z", "w")]
    [InlineData("github-release", "x", "y")]
    [InlineData("release-bundle")]
    [InlineData("release-bundle", "x", "y")]
    [InlineData("release-bundle", "x", "y", "z", "w")]
    [InlineData("release-bundle", "x", "y", "z")]
    [InlineData("pages")]
    [InlineData("pages", "Web")]
    [InlineData("pages", "Web", "site", "x")]
    [InlineData("pages", "Web", "site", "x", "y", "z")]
    [InlineData("pages", "Web", "site", "x", "y")]
    [InlineData("record")]
    [InlineData("record", "x")]
    [InlineData("cloudflare")]
    [InlineData("--help", "x")]
    [InlineData("--help", "x", "y")]
    [InlineData("--help", "x", "y", "z")]
    [InlineData("-h", "x")]
    [InlineData("-h", "x", "y")]
    [InlineData("-h", "x", "y", "z")]
    [InlineData("--version", "x")]
    [InlineData("--version", "x", "y")]
    [InlineData("--version", "x", "y", "z")]
    public void Run_ShouldFailNamingWhatWasGiven_WhenItIsNotACommand(params string[] arguments)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(arguments, output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains($"'{string.Join(' ', arguments)}' is not a command. Run 'remotedeploytool --help'.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Drops_ShouldSaySo_WhenTheDropRootDoesNotExist()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("missing");
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["drops"], output.Pipeline, TestFactory.Environment(root));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal($"There are no drops in {root}.", output.Out.Trim());
    }

    [Fact]
    public void Drops_ShouldListEveryDropNewestFirst_WhenSomeHaveNoManifest()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa"), TestFactory.App("Api", "bbb")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.002") with { Sha = null });
        Directory.CreateDirectory(directory.Combine("2026.10.07.001"));
        Directory.CreateDirectory(directory.Combine(".staging-2026.10.08.002"));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["drops"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            ["2026.10.08.001  abc1234  2 artifact(s)", "2026.10.07.002  no commit  0 artifact(s)", "2026.10.07.001  no manifest"],
            Lines(output.Out));
    }

    [Fact]
    public void Show_ShouldListTheNewestDropsArtifacts_WhenNoDropIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.App("Old", "0123456789abcdef")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest(
            "2026.10.08.001",
            TestFactory.App("Web", "0123456789abcdef"),
            TestFactory.Package("Lib", "1.2.3", "fedcba9876543210")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["show"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            ["2026.10.08.001  abc1234  2 artifact(s)", "  app      Web  0123456789ab", "  package  Lib 1.2.3  fedcba987654"],
            Lines(output.Out));
    }

    [Fact]
    public void Show_ShouldListTheNamedDrop_WhenOneIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.App("Old", "0123456789abcdef")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001"));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["show", "2026.10.07.001"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["2026.10.07.001  abc1234  1 artifact(s)", "  app      Old  0123456789ab"], Lines(output.Out));
    }

    [Theory]
    [InlineData("latest", "'latest' is not a drop name. Drops are named yyyy.MM.dd.NNN.")]
    [InlineData("2026.10.09.001", "there is no drop 2026.10.09.001 in ")]
    public void Show_ShouldFailNamingTheProblem_WhenTheNamedDropCannotBeShown(string drop, string expected)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001"));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["show", drop], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains(expected, output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_ShouldFail_WhenThereAreNoDrops()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["show"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains($"there are no drops in {directory.Path}.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_ShouldFailNamingTheFile_WhenTheDropHasNoManifest()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        Directory.CreateDirectory(directory.Combine("2026.10.08.001"));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["show"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("the drop was made by a release that wrote no manifest.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Changes_ShouldListEachArtifactAndCountWhatToDeploy_WhenComparedWithTheNewestDrop()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest(
            "2026.10.07.001",
            TestFactory.App("Web", "aaa"),
            TestFactory.Package("Lib", "1.0.0", "ccc"),
            TestFactory.App("Old", "ddd")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest(
            "2026.10.08.001",
            TestFactory.App("Web", "aaa"),
            TestFactory.Package("Lib", "1.1.0", "CCC"),
            TestFactory.App("New", "eee")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["changes", "2026.10.07.001"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            [
                "From 2026.10.07.001 to 2026.10.08.001:",
                "  changed   package  Lib 1.1.0",
                "  added     app      New",
                "  removed   app      Old",
                "  unchanged app      Web",
                "2 to deploy: 1 added, 1 changed; 1 unchanged, 1 removed.",
            ],
            Lines(output.Out));
    }

    [Fact]
    public void Changes_ShouldNameTheRemovedPackagesOldVersion_WhenComparingTwoNamedDrops()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.Package("Gone", "2.0.0", "aaa")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.002"));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Back", "1.0.0", "bbb")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["changes", "2026.10.07.001", "2026.10.07.002"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            ["From 2026.10.07.001 to 2026.10.07.002:", "  removed   package  Gone 2.0.0", "0 to deploy: 0 added, 0 changed; 0 unchanged, 1 removed."],
            Lines(output.Out));
    }

    [Fact]
    public void NuGet_ShouldPushFromTheNamedDropToTheFeedGiven_WhenTheFeedIsADirectory()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.Package("Lib", "1.0.0", "aaa")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var feed = directory.Combine("feed");
        var pushed = new List<string>();

        // Act
        var exitCode = CommandLine.Run(
            ["nuget", "Lib", "Other", "--drop", "2026.10.07.001", "--same-version"],
            TestFactory.Silence(),
            TestFactory.Environment(directory.Path, feed, apiKey: null),
            new DeployServices { FeedFor = options => new RecordingFeed(options.NuGetSource, pushed) });

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal([$"{feed} <- Lib.1.0.0.nupkg"], pushed);
    }

    [Theory]
    [InlineData("local-feed", null)]
    [InlineData("https://feed.test/v3/index.json", "key")]
    public void NuGet_ShouldPushFromTheNewestDrop_WhenTheFeedHasWhatItNeeds(string source, string? apiKey)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.Package("Lib", "1.0.0", "aaa")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var pushed = new List<string>();

        // Act
        var exitCode = CommandLine.Run(
            ["nuget", "Lib"],
            TestFactory.Silence(),
            TestFactory.Environment(directory.Path, source, apiKey),
            new DeployServices { FeedFor = options => new RecordingFeed(options.NuGetSource, pushed) });

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal([$"{source} <- Lib.1.1.0.nupkg"], pushed);
    }

    [Fact]
    public void NuGet_ShouldFailWithoutPushing_WhenAFeedOnTheWebHasNoKey()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var pushed = new List<string>();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["nuget", "Lib"], output.Pipeline, TestFactory.Environment(directory.Path), new DeployServices { FeedFor = options => new RecordingFeed(options.NuGetSource, pushed) });

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Empty(pushed);
        Assert.Contains("NUGET_API_KEY is not set; https://api.nuget.org/v3/index.json takes packages only with a key.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NuGet_ShouldPushWithTheKeyExchangedForTheRunIdentity_WhenNuGetHasNoKey()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var pushed = new List<string>();
        var keys = new List<string?>();
        var services = new DeployServices
        {
            Http = () => new HttpClient(new IdentityExchange()),
            FeedFor = options =>
            {
                keys.Add(options.NuGetApiKey);
                return new RecordingFeed(options.NuGetSource, pushed);
            },
        };

        // Act
        var exitCode = CommandLine.Run(["nuget", "Lib"], TestFactory.Silence(), RunIdentity(directory.Path, "https://api.nuget.org/v3/index.json"), services);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["exchanged-key"], keys);
        Assert.Equal(["https://api.nuget.org/v3/index.json <- Lib.1.1.0.nupkg"], pushed);
    }

    [Theory]
    [InlineData("NUGET_USER")]
    [InlineData("ACTIONS_ID_TOKEN_REQUEST_URL")]
    [InlineData("ACTIONS_ID_TOKEN_REQUEST_TOKEN")]
    public void NuGet_ShouldFailWithoutPushing_WhenTheRunIdentityIsIncomplete(string missing)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var pushed = new List<string>();
        var output = new CapturedOutput();
        var environment = RunIdentity(directory.Path, "https://api.nuget.org/v3/index.json");
        string? Read(string name) => name == missing ? null : environment(name);

        // Act
        var exitCode = CommandLine.Run(["nuget", "Lib"], output.Pipeline, Read, new DeployServices { FeedFor = options => new RecordingFeed(options.NuGetSource, pushed) });

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Empty(pushed);
        Assert.Contains("NUGET_API_KEY is not set; https://api.nuget.org/v3/index.json takes packages only with a key.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NuGet_ShouldFailWithoutPushing_WhenTheRunIdentityIsForAnotherFeed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.Package("Lib", "1.1.0", "bbb")));
        var pushed = new List<string>();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["nuget", "Lib"], output.Pipeline, RunIdentity(directory.Path, "https://feed.test/v3/index.json"), new DeployServices { FeedFor = options => new RecordingFeed(options.NuGetSource, pushed) });

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Empty(pushed);
        Assert.Contains("NUGET_API_KEY is not set; https://feed.test/v3/index.json takes packages only with a key.", output.Error, StringComparison.Ordinal);
    }

    private static Func<string, string?> RunIdentity(string dropRoot, string source) => name => name switch
    {
        "REMOTEDEPLOYTOOL_DROP_ROOT" => dropRoot,
        "REMOTEDEPLOYTOOL_NUGET_SOURCE" => source,
        "NUGET_USER" => "radivoje",
        "ACTIONS_ID_TOKEN_REQUEST_URL" => "https://token.actions.test/request?api-version=2.0",
        "ACTIONS_ID_TOKEN_REQUEST_TOKEN" => "request-token",
        _ => null,
    };

    private sealed class IdentityExchange : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.Method == HttpMethod.Get ? "{\"value\":\"identity\"}" : "{\"apiKey\":\"exchanged-key\"}";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(content) });
        }
    }

    [Theory]
    [InlineData("nuget")]
    [InlineData("nuget", "--same-version")]
    public void NuGet_ShouldFail_WhenNoPackageIsNamed(params string[] arguments)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(arguments, output.Pipeline, TestFactory.Environment(directory.Path, "feed", null));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("name the packages to push, as an id or a prefix such as Bitenovac.DecompressionCalculator.*.", output.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--force")]
    [InlineData("--drop")]
    public void NuGet_ShouldFailNamingTheOption_WhenItIsUnknownOrHasNoValue(string option)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["nuget", "Lib", option], output.Pipeline, TestFactory.Environment(directory.Path, "feed", null));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains($"'{option}' is not an option of nuget, or it needs a value.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_ShouldWriteTheNewestDropsApp_WhenNoDropIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        foreach (var (drop, title) in new[] { ("2026.10.07.001", "older"), ("2026.10.08.001", "newer") })
        {
            var path = TestFactory.Drop(directory.Path, TestFactory.Manifest(drop, TestFactory.App("Web", "aaa")));
            TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), title);
        }

        // Act
        var exitCode = CommandLine.Run(["pages", "Web", directory.Combine("site")], TestFactory.Silence(), TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("newer", File.ReadAllText(directory.Combine("site/index.html")));
    }

    [Fact]
    public void Pages_ShouldWriteTheNamedDropsApp_WhenADropIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        foreach (var (drop, title) in new[] { ("2026.10.07.001", "older"), ("2026.10.08.001", "newer") })
        {
            var path = TestFactory.Drop(directory.Path, TestFactory.Manifest(drop, TestFactory.App("Web", "aaa")));
            TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), title);
        }

        // Act
        var exitCode = CommandLine.Run(
            ["pages", "Web", directory.Combine("site"), "--drop", "2026.10.07.001"], TestFactory.Silence(), TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("older", File.ReadAllText(directory.Combine("site/index.html")));
    }

    [Fact]
    public void Status_ShouldFail_WhenNoLedgerIsKept()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["status"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("REMOTEDEPLOYTOOL_LEDGER_DIR is not set, so no ledger of deployments is kept.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Status_ShouldSaySo_WhenNothingWasRecorded()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var ledger = directory.Combine("ledger");
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["status"], output.Pipeline, Ledgered(directory, ledger));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal($"No deployments are recorded in {ledger}.", output.Out.Trim());
    }

    [Fact]
    public void Status_ShouldSayWhereEachArtifactStands_WhenDeploymentsWereRecorded()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.App("Web", "aaa"), TestFactory.App("Api", "bbb")));
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa"), TestFactory.App("Api", "bbb")));
        var environment = Ledgered(directory, directory.Combine("ledger"));
        var clock = new ManualTime(TestFactory.Created);
        var services = new DeployServices { Time = clock };
        CommandLine.Run(["record", "staging", "Web", "--drop", "2026.10.07.001"], TestFactory.Silence(), environment, services);
        clock.Now = clock.Now.AddHours(1);
        CommandLine.Run(["record", "staging", "Web", "--drop", "2026.10.08.001", "--failed", "upload timed out"], TestFactory.Silence(), environment, services);
        CommandLine.Run(["record", "staging", "Api", "--failed", "no token"], TestFactory.Silence(), environment, services);
        CommandLine.Run(["record", "github-pages", "Web"], TestFactory.Silence(), environment, services);
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["status"], output.Pipeline, environment);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(
            [
                "github-pages  app Web  2026.10.08.001  succeeded  2026-10-07 13:00Z",
                "staging  app Api  2026.10.08.001  failed  2026-10-07 13:00Z; none has gone through",
                "staging  app Web  2026.10.08.001  failed  2026-10-07 13:00Z; 2026.10.07.001 is the last that went through",
            ],
            Lines(output.Out));
    }

    [Fact]
    public void Record_ShouldSayWhatItRecorded_WhenTheDropHoldsTheArtifact()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa") with { Fingerprint = "web-full" }));
        var ledger = directory.Combine("ledger");
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["record", "github-pages", "Web"], output.Pipeline, Ledgered(directory, ledger), new DeployServices { Time = new ManualTime(TestFactory.Created) });

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("Recorded Web from drop 2026.10.08.001 as succeeded on github-pages.", output.Out.Trim());
        var row = Assert.Single(new Ledger(ledger).All());
        Assert.Equal(("github-pages", "Web", "web-full", TestFactory.Created, "host-2", "555-3"), (row.Target, row.Artifact, row.Fingerprint, row.Time, row.Machine, row.BuildId));
    }

    [Fact]
    public void Record_ShouldFailNamingTheArtifact_WhenTheDropDoesNotHoldIt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["record", "github-pages", "Api"], output.Pipeline, Ledgered(directory, directory.Combine("ledger")));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("drop 2026.10.08.001 holds no Api.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_ShouldFail_WhenNoLedgerIsKept()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["record", "github-pages", "Web"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("REMOTEDEPLOYTOOL_LEDGER_DIR is not set, so there is no ledger to record in.", output.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--drop")]
    [InlineData("--failed")]
    [InlineData("--force")]
    public void Record_ShouldFailNamingTheOption_WhenItIsUnknownOrHasNoValue(string option)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["record", "github-pages", "Web", option], output.Pipeline, Ledgered(directory, directory.Combine("ledger")));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains($"'{option}' is not an option of record, or it needs a value.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_ShouldWriteTheDropLastDeployedToTheTarget_WhenPromotingFromIt()
    {
        // Arrange
        // Staging last took 2026.10.07.001; a newer drop exists, and a later staging attempt failed.
        using var directory = TestFactory.Directory();
        foreach (var (drop, title) in new[] { ("2026.10.07.001", "staged"), ("2026.10.08.001", "newer") })
        {
            var path = TestFactory.Drop(directory.Path, TestFactory.Manifest(drop, TestFactory.App("Web", "aaa")));
            TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), title);
        }

        var environment = Ledgered(directory, directory.Combine("ledger"));
        CommandLine.Run(["record", "cloudflare-pages:planner-staging/main", "Web", "--drop", "2026.10.07.001"], TestFactory.Silence(), environment);
        CommandLine.Run(["record", "cloudflare-pages:planner-staging/main", "Web", "--failed", "upload timed out"], TestFactory.Silence(), environment);

        // Act
        var exitCode = CommandLine.Run(["pages", "Web", directory.Combine("site"), "--from", "cloudflare-pages:planner-staging/main"], TestFactory.Silence(), environment);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("staged", File.ReadAllText(directory.Combine("site/index.html")));
    }

    [Fact]
    public void Pages_ShouldWriteThePromotedDropToTheStepOutputs_WhenGivenThem()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var path = TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.07.001", TestFactory.App("Web", "aaa")));
        TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), "staged");
        var ledger = Ledgered(directory, directory.Combine("ledger"));
        CommandLine.Run(["record", "cloudflare-pages:planner-staging/main", "Web", "--drop", "2026.10.07.001"], TestFactory.Silence(), ledger);
        var outputs = directory.Combine("github-output");
        var environment = (string name) => name == "GITHUB_OUTPUT" ? outputs : ledger(name);

        // Act
        var exitCode = CommandLine.Run(["pages", "Web", directory.Combine("site"), "--from", "cloudflare-pages:planner-staging/main"], TestFactory.Silence(), environment);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("drop=2026.10.07.001\n", File.ReadAllText(outputs));
    }

    [Fact]
    public void Pages_ShouldFail_WhenTheAppNeverWentThroughToTheTarget()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.Drop(directory.Path, TestFactory.Manifest("2026.10.08.001", TestFactory.App("Web", "aaa")));
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["pages", "Web", directory.Combine("site"), "--from", "staging"], output.Pipeline, Ledgered(directory, directory.Combine("ledger")));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("Web has never gone through to staging, so there is nothing to promote.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_ShouldFail_WhenPromotingWithoutALedger()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["pages", "Web", directory.Combine("site"), "--from", "staging"], output.Pipeline, TestFactory.Environment(directory.Path));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("REMOTEDEPLOYTOOL_LEDGER_DIR is not set, so there is no ledger to promote from.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Cloudflare_ShouldDeployTheNamedDropToTheBranchGiven_WhenCloudflareIsReachable()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        foreach (var drop in new[] { "2026.10.07.001", "2026.10.08.001" })
        {
            var path = TestFactory.Drop(directory.Path, TestFactory.Manifest(drop, TestFactory.App("Web", "aaa")));
            TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), drop);
        }

        var calls = new List<IReadOnlyList<string>>();
        var services = new DeployServices { Run = (_, arguments, _) => { calls.Add(arguments); return (0, ""); } };

        // Act
        var exitCode = CommandLine.Run(
            ["cloudflare", "Web", "--project", "planner-staging", "--branch", "preview", "--drop", "2026.10.07.001"],
            TestFactory.Silence(),
            WithCloudflare(directory),
            services);

        // Assert
        Assert.Equal(0, exitCode);
        var arguments = Assert.Single(calls);
        Assert.Equal(("planner-staging", "preview", "Drop 2026.10.07.001"), (arguments[6], arguments[8], arguments[^1]));
    }

    [Fact]
    public void Cloudflare_ShouldDeployTheNewestDropToMain_WhenNeitherIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        foreach (var drop in new[] { "2026.10.07.001", "2026.10.08.001" })
        {
            var path = TestFactory.Drop(directory.Path, TestFactory.Manifest(drop, TestFactory.App("Web", "aaa")));
            TestFactory.WriteFile(Path.Combine(path, "apps/Web/wwwroot/index.html"), drop);
        }

        var calls = new List<IReadOnlyList<string>>();
        var services = new DeployServices { Run = (_, arguments, _) => { calls.Add(arguments); return (0, ""); } };

        // Act
        var exitCode = CommandLine.Run(["cloudflare", "Web", "--project", "planner-staging"], TestFactory.Silence(), WithCloudflare(directory), services);

        // Assert
        Assert.Equal(0, exitCode);
        var arguments = Assert.Single(calls);
        Assert.Equal(("main", "Drop 2026.10.08.001"), (arguments[8], arguments[^1]));
    }

    [Theory]
    [InlineData(null, null, "CLOUDFLARE_API_TOKEN and CLOUDFLARE_ACCOUNT_ID must be set for Wrangler to reach Cloudflare.")]
    [InlineData("token", "", "CLOUDFLARE_ACCOUNT_ID must be set for Wrangler to reach Cloudflare.")]
    [InlineData("", "account", "CLOUDFLARE_API_TOKEN must be set for Wrangler to reach Cloudflare.")]
    public void Cloudflare_ShouldFailWithoutRunningWrangler_WhenCloudflareCannotBeReached(string? token, string? account, string expected)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var calls = 0;
        var services = new DeployServices { Run = (_, _, _) => { calls++; return (0, ""); } };
        var output = new CapturedOutput();
        string? Read(string name) => name switch
        {
            "REMOTEDEPLOYTOOL_DROP_ROOT" => directory.Path,
            "CLOUDFLARE_API_TOKEN" => token,
            "CLOUDFLARE_ACCOUNT_ID" => account,
            _ => null,
        };

        // Act
        var exitCode = CommandLine.Run(["cloudflare", "Web", "--project", "planner-staging"], output.Pipeline, Read, services);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal(0, calls);
        Assert.Contains(expected, output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Cloudflare_ShouldFail_WhenNoProjectIsNamed()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["cloudflare", "Web", "--branch", "main"], output.Pipeline, WithCloudflare(directory));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("name the Cloudflare Pages project with --project.", output.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--project")]
    [InlineData("--branch")]
    [InlineData("--drop")]
    [InlineData("--force")]
    public void Cloudflare_ShouldFailNamingTheOption_WhenItIsUnknownOrHasNoValue(string option)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var output = new CapturedOutput();

        // Act
        var exitCode = CommandLine.Run(["cloudflare", "Web", option], output.Pipeline, WithCloudflare(directory));

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains($"'{option}' is not an option of cloudflare, or it needs a value.", output.Error, StringComparison.Ordinal);
    }

    private static Func<string, string?> WithCloudflare(TemporaryDirectory directory) =>
        name => name switch
        {
            "REMOTEDEPLOYTOOL_DROP_ROOT" => directory.Path,
            "CLOUDFLARE_API_TOKEN" => "token",
            "CLOUDFLARE_ACCOUNT_ID" => "account",
            _ => null,
        };

    private static Func<string, string?> Ledgered(TemporaryDirectory directory, string ledger) =>
        name => name switch
        {
            "REMOTEDEPLOYTOOL_DROP_ROOT" => directory.Path,
            "REMOTEDEPLOYTOOL_LEDGER_DIR" => ledger,
            "REMOTEDEPLOYTOOL_MACHINE" => "host-2",
            "GITHUB_RUN_ID" => "555",
            "GITHUB_RUN_ATTEMPT" => "3",
            _ => null,
        };

    private sealed class RecordingFeed(string source, List<string> pushed) : IPackageFeed
    {
        public PushOutcome Push(string packagePath, string id, string version)
        {
            pushed.Add($"{source} <- {Path.GetFileName(packagePath)}");
            return PushOutcome.Pushed;
        }
    }

    private static string[] Lines(string text) =>
        text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}
