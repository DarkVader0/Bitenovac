using Bitenovac.RemoteBuildTool.Core.Processes;
using Bitenovac.RemoteBuildTool.MsBuild;
using Bitenovac.RemoteBuildTool.Planning;
using Bitenovac.RemoteBuildTool.Telemetry;
using Bitenovac.RemoteBuildTool.Testing;
using Bitenovac.RemoteBuildTool.Toolchains;
using Bitenovac.RemoteBuildTool.Toolchains.DotNet;

namespace Bitenovac.RemoteBuildTool.Unit.Tests;

public sealed class DotNetToolchainTests
{
    [Fact]
    public void Prepare_ShouldFail_WhenTheRestoreFails()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { RestoreExitCode = 1 };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var output = new CapturedOutput();
        using var stage = StageRecorder.Start(options, output.Pipeline, "plan");

        // Act
        var preparation = toolchain.Prepare(options, ByConfiguration(Project(directory, "src/A/A.csproj")), output.Pipeline, stage);

        // Assert
        Assert.Equal(1, preparation.ExitCode);
        Assert.Contains("restore failed (exit 1).", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Prepare_ShouldReadThePackageClosureAgain_WhenTheRestoreSucceeds()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        using var stage = StageRecorder.Start(options, TestFactory.Silence(), "plan");
        var project = Project(directory, "src/A/A.csproj") with { OwnHashInputs = ["source:A.cs=1", "package:Old/1.0.0"] };

        // Act
        var preparation = toolchain.Prepare(options, ByConfiguration(project), TestFactory.Silence(), stage);

        // Assert
        Assert.Equal(0, preparation.ExitCode);
        Assert.Equal(["source:A.cs=1"], preparation.ByConfiguration["Debug"].Single().OwnHashInputs);
    }

    [Fact]
    public void Build_ShouldNotBuild_WhenRestoringWhatThePlanDidNotRestoreFails()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { RestoreExitCode = 2 };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var output = new CapturedOutput();
        using var stage = StageRecorder.Start(options, output.Pipeline, "build", "Debug");

        // Act
        var exitCode = toolchain.Build(options, [Entry(directory, "src/A/A.csproj")], "Debug", output.Pipeline, stage);

        // Assert
        Assert.Equal(2, exitCode);
        Assert.Equal(["restore"], msBuild.Calls);
        Assert.Contains("restore failed (exit 2).", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_ShouldRecordEveryProjectAsFailed_WhenTheBuildFails()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { BuildExitCode = 1 };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "build", "Debug");

        // Act
        var exitCode = toolchain.Build(options, [Entry(directory, "src/A/A.csproj")], "Debug", output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal(["restore", "build"], msBuild.Calls);
        Assert.Contains("build failed (exit 1).", output.Error, StringComparison.Ordinal);
        var target = Assert.Single(Targets(options));
        Assert.Equal((false, 1, null), (target.Succeeded, target.ExitCode, target.DurationMS));
    }

    [Fact]
    public void Build_ShouldKeepItsLogsUnderTheSlotsName_WhenItBuildsOneUnitOfSeveral()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var entry = Entry(directory, "src/A/A.csproj");
        TestFactory.WriteFile(directory.Combine("src/A/obj/project.assets.json"), "{}");
        var msBuild = new FakeMsBuild
        {
            PerformanceLog = $"""
                Project Performance Summary:
                      120 ms  {entry.FullPath}   1 calls
                """,
        };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var stage = StageRecorder.Start(options, TestFactory.Silence(), "build", "Debug");

        // Act
        var exitCode = toolchain.Build(options, [entry], "Debug", new BuildSlot("unit-2", 3), TestFactory.Silence(), stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["build unit-2 with 3 core(s)"], msBuild.Calls);
        Assert.True(File.Exists(options.MsBuildLogs("build-Debug-unit-2").PerformanceLogPath));
        Assert.Equal(120L, Assert.Single(Targets(options)).DurationMS);
    }

    [Fact]
    public void Build_ShouldTakeEachProjectsTimeFromTheLog_WhenThePlanAlreadyRestoredIt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var entry = Entry(directory, "src/A/A.csproj");
        TestFactory.WriteFile(directory.Combine("src/A/obj/project.assets.json"), "{}");
        var msBuild = new FakeMsBuild
        {
            PerformanceLog = $"""
                Project Performance Summary:
                      346 ms  {entry.FullPath}   1 calls
                """,
        };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var stage = StageRecorder.Start(options, TestFactory.Silence(), "build", "Debug");

        // Act
        var exitCode = toolchain.Build(options, [entry], "Debug", TestFactory.Silence(), stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["build"], msBuild.Calls);
        var target = Assert.Single(Targets(options));
        Assert.Equal((true, 346L, "main's entry could not be materialised"), (target.Succeeded, target.DurationMS, target.WhyCacheMiss));
    }

    [Fact]
    public void Publish_ShouldPublishOncePerTargetFramework_WhenAnApplicationHasSeveral()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild();
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        using var stage = StageRecorder.Start(options, TestFactory.Silence(), "release");
        var entry = Entry(directory, "src/App/App.csproj", new() { ["OutputType"] = "Exe", ["TargetFrameworks"] = "net11.0;net10.0" });

        // Act
        var exitCode = toolchain.Publish(options, [entry], "2026.10.14.001", directory.Combine("drop"), TestFactory.Silence(), stage);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["restore", "build", "publish App net11.0 into net11.0", "publish App net10.0 into net10.0"], msBuild.Calls);
    }

    [Fact]
    public void Publish_ShouldDeployNothing_WhenTheReleaseBuildFails()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { BuildExitCode = 1 };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        using var stage = StageRecorder.Start(options, TestFactory.Silence(), "release");

        // Act
        var exitCode = toolchain.Publish(options, [Entry(directory, "src/A/A.csproj", Executable)], "2026.10.14.001", directory.Combine("drop"), TestFactory.Silence(), stage);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.DoesNotContain("publish", msBuild.Calls);
    }

    [Fact]
    public void Publish_ShouldPublishApplicationsAndPackLibraries_WhenTheReleaseBuildSucceeds()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { PublishCpuTime = TimeSpan.FromSeconds(3) };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries =
        [
            Entry(directory, "src/App/App.csproj", Executable),
            Entry(directory, "src/Tool/Tool.csproj", new() { ["OutputType"] = "Exe", ["PackAsTool"] = "true", ["IsPackable"] = "true" }),
            Entry(directory, "src/Lib/Lib.csproj", new() { ["IsPackable"] = "true" }),
            Entry(directory, "src/Internal/Internal.csproj", new() { ["IsPackable"] = "false" }),
            Entry(directory, "src/Sample/Sample.csproj", new() { ["OutputType"] = "WinExe", ["IsPublishable"] = "false" }),
        ];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal(["restore", "build", "publish App", "pack Tool", "pack Lib"], msBuild.Calls);
        Assert.Contains("--- Internal: nothing to deploy", output.Out, StringComparison.Ordinal);
        Assert.Contains("--- Sample: nothing to deploy", output.Out, StringComparison.Ordinal);
        var deployed = Targets(options).Where(target => target.Kind != "build").OrderBy(target => target.Project, StringComparer.Ordinal);
        Assert.Equal(
            [("src/App/App.csproj", "publish", 3000L), ("src/Lib/Lib.csproj", "pack", null), ("src/Tool/Tool.csproj", "pack", null)],
            deployed.Select(target => (target.Project, target.Kind!, target.CpuTimeMS)));
    }

    [Fact]
    public void Publish_ShouldBuildEachDeclaredBundleIntoTheDrop_WhenProjectsDeclareOne()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.WriteFile(directory.Combine("bundles.json"), "{\"deploy\":{\"destination\":\"runner/deploy-tools\",\"files\":[]}}");
        TestFactory.WriteFile(directory.Combine("drop/apps/Deploy/Deploy"), "tool");
        TestFactory.WriteFile(directory.Combine("drop/apps/Runner/Runner"), "other");
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries =
        [
            Entry(directory, "src/Deploy/Deploy.csproj", Bundled("deploy", "1.0.0", "remotedeploytool")),
            Entry(directory, "src/Runner/Runner.csproj", Bundled("deploy", "1.0.0")),
        ];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("--- bundle deploy: bitenovac-deploy-1.0.0.tar.gz", output.Out, StringComparison.Ordinal);
        Assert.True(File.Exists(directory.Combine("drop/bundles/bitenovac-deploy-1.0.0.tar.gz")));
    }

    [Fact]
    public void Publish_ShouldLeaveOutAProjectThatIsNotPublished_WhenItDeclaresABundle()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        var properties = Bundled("deploy", "1.0.0", "remotedeploytool");
        properties["IsPublishable"] = "false";
        PlanEntry[] entries = [Entry(directory, "src/Deploy/Deploy.csproj", properties)];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Contains("--- Deploy: nothing to deploy", output.Out, StringComparison.Ordinal);
        Assert.False(Directory.Exists(directory.Combine("drop/bundles")));
    }

    [Fact]
    public void Publish_ShouldFail_WhenABundleIsNotDefined()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.WriteFile(directory.Combine("drop/apps/Deploy/Deploy"), "tool");
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries = [Entry(directory, "src/Deploy/Deploy.csproj", Bundled("deploy", "1.0.0", "remotedeploytool"))];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("bundle deploy is declared by a project but not defined in bundles.json.", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Publish_ShouldFail_WhenTheBundleDefinitionsAreNotJson()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.WriteFile(directory.Combine("bundles.json"), "not json");
        TestFactory.WriteFile(directory.Combine("drop/apps/Deploy/Deploy"), "tool");
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries = [Entry(directory, "src/Deploy/Deploy.csproj", Bundled("deploy", "1.0.0", "remotedeploytool"))];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("bundles.json is not valid JSON", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Publish_ShouldFail_WhenABundleMixesVersions()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        TestFactory.WriteFile(directory.Combine("bundles.json"), "{\"deploy\":{\"destination\":\"runner/deploy-tools\",\"files\":[]}}");
        var options = TestFactory.TelemetryOptions(directory);
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var output = new CapturedOutput();
        var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries =
        [
            Entry(directory, "src/Deploy/Deploy.csproj", Bundled("deploy", "1.0.0")),
            Entry(directory, "src/Runner/Runner.csproj", Bundled("deploy", "2.0.0")),
        ];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);
        stage.Complete(exitCode);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("bundle deploy mixes versions", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Publish_ShouldStop_WhenAProjectFailsToDeploy()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var options = TestFactory.TelemetryOptions(directory);
        var msBuild = new FakeMsBuild { PublishExitCode = 4 };
        using var toolchain = new DotNetToolchain(directory.Path, msBuild);
        var output = new CapturedOutput();
        using var stage = StageRecorder.Start(options, output.Pipeline, "release");
        PlanEntry[] entries = [Entry(directory, "src/App/App.csproj", Executable), Entry(directory, "src/Other/Other.csproj", Executable)];

        // Act
        var exitCode = toolchain.Publish(options, entries, "2026.10.14.001", directory.Combine("drop"), output.Pipeline, stage);

        // Assert
        Assert.Equal(4, exitCode);
        Assert.Equal(["restore", "build", "publish App"], msBuild.Calls);
        Assert.Contains("could not deploy src/App/App.csproj (exit 4).", output.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void TestVariants_ShouldReturnTheProjectItself_WhenItHasOneTargetFramework()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var entry = Entry(directory, "tests/A/A.Tests.csproj", new() { ["RunCommand"] = "/repo/tests/A/bin/A.Tests" });

        // Act
        var variants = toolchain.TestVariants(entry);

        // Assert
        var variant = Assert.Single(variants);
        Assert.Equal("", variant.Suffix);
        Assert.Same(entry, variant.Entry);
    }

    [Fact]
    public void TestVariants_ShouldReturnOneRunPerTargetFramework_WhenTheProjectHasSeveral()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var entry = Entry(directory, "tests/A/A.Tests.csproj", new()
        {
            ["RunCommand"] = "",
            ["TargetFrameworks"] = "net11.0; net10.0",
            ["RunCommand:net11.0"] = "/repo/tests/A/bin/net11.0/A.Tests",
            ["RunCommand:net10.0"] = "/repo/tests/A/bin/net10.0/A.Tests",
        });

        // Act
        var variants = toolchain.TestVariants(entry);

        // Assert
        Assert.Equal(["net11.0", "net10.0"], variants.Select(variant => variant.Suffix));
        Assert.Equal(
            ["/repo/tests/A/bin/net11.0/A.Tests", "/repo/tests/A/bin/net10.0/A.Tests"],
            variants.Select(variant => variant.Entry.Properties["RunCommand"]));
    }

    [Fact]
    public void RunTests_ShouldThrow_WhenTheTestExecutableWasNeverBuilt()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var entry = Entry(directory, "tests/A/A.Tests.csproj", new() { ["RunCommand"] = directory.Combine("tests/A/bin/A.Tests") });

        // Act
        Action act = () => toolchain.RunTests(entry, "Debug", "A.Tests", directory.Combine("results"));

        // Assert
        var exception = Assert.Throws<InvalidOperationException>(act);
        Assert.StartsWith("No built test executable found for tests/A/A.Tests.csproj (Debug)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RunTests_ShouldRunTheBuiltExecutable_WhenItExists()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var entry = Entry(directory, "tests/A/A.Tests.csproj", new() { ["RunCommand"] = NoTestsExecutable(directory) });

        // Act
        var result = toolchain.RunTests(entry, "Debug", "A.Tests", directory.Combine("results"));

        // Assert
        Assert.Equal(TestRunOutcome.NoTestsRan, result.Outcome);
        Assert.NotNull(result.Usage);
    }

    [Theory]
    [InlineData("OutputType=Exe", "App")]
    [InlineData("IsPackable=true", "App")]
    [InlineData("IsPackable=true;PackageId=Bitenovac.App", "Bitenovac.App")]
    [InlineData("IsPackable=true;PackageId=", "App")]
    [InlineData("OutputType=Exe;PackageId=Bitenovac.App", "App")]
    [InlineData("OutputType=Exe;PackAsTool=true;IsPackable=true;PackageId=Bitenovac.App.Tool", "Bitenovac.App.Tool")]
    public void DeployedName_ShouldNameAPackageByItsIdAndEverythingElseByItsFile_WhenAReleaseDropsIt(string properties, string expected)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        using var toolchain = new DotNetToolchain(directory.Path, new FakeMsBuild());
        var entry = Entry(directory, "src/App/App.csproj", properties.Split(';').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]));

        // Act
        var name = toolchain.DeployedName(entry);

        // Assert
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData("package:Microsoft.Testing.Extensions.TrxReport/2.0.0", nameof(TestReport.Trx))]
    [InlineData("package:xunit.v3.core/3.1.0", nameof(TestReport.XunitTrx))]
    [InlineData("package:xunit.v3.core.mtp-v1/3.1.0", nameof(TestReport.XunitTrx))]
    [InlineData("package:XUNIT.V3.CORE.MTP-V2/3.1.0", nameof(TestReport.XunitTrx))]
    [InlineData("package:NUnit/4.0.0", nameof(TestReport.None))]
    public void ReportOf_ShouldFollowTheTestFramework_WhenThePackageClosureNamesIt(string package, string expected)
    {
        // Arrange
        var entry = TestFactory.Entry("tests/A/A.Tests.csproj", ownHashInputs: ["source:A.cs=1", package]);

        // Act
        var report = DotNetToolchain.ReportOf(entry);

        // Assert
        Assert.Equal(Enum.Parse<TestReport>(expected), report);
    }

    /// <summary>
    /// Writes a script that exits as a test project that ran no tests does, runnable as it stands.
    /// </summary>
    private static string NoTestsExecutable(TemporaryDirectory directory)
    {
        if (OperatingSystem.IsWindows())
            return TestFactory.WriteFile(directory.Combine("tests/A/bin/A.Tests.cmd"), "@exit 8\r\n");

        var script = TestFactory.WriteFile(directory.Combine("tests/A/bin/A.Tests"), "#!/bin/sh\nexit 8\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    private static Dictionary<string, string> Executable => new() { ["OutputType"] = "Exe" };

    private static Dictionary<string, string> Bundled(string bundle, string version, string fileName = "") =>
        new() { ["OutputType"] = "Exe", ["PublishBundle"] = bundle, ["VersionPrefix"] = version, ["BundleFileName"] = fileName };

    private static EvaluatedProject Project(TemporaryDirectory directory, string relativePath) =>
        new(
            TestFactory.Id(relativePath),
            directory.Combine(relativePath),
            DotNetToolchain.ToolchainName,
            [],
            IsTestProject: false,
            ExcludeFromCoverage: false,
            MinimumLineCoverage: 100,
            MinimumBranchCoverage: 100,
            CacheTestResults: true,
            Skip: false,
            Path.GetFileNameWithoutExtension(relativePath),
            new Dictionary<string, string>(),
            []);

    private static IReadOnlyDictionary<string, IReadOnlyList<EvaluatedProject>> ByConfiguration(EvaluatedProject project) =>
        new Dictionary<string, IReadOnlyList<EvaluatedProject>> { ["Debug"] = [project], ["Release"] = [project] };

    private static PlanEntry Entry(TemporaryDirectory directory, string relativePath, Dictionary<string, string>? properties = null, bool isTestProject = false) =>
        TestFactory.Entry(relativePath, fullPath: directory.Combine(relativePath), properties: properties, isTestProject: isTestProject);

    private static IEnumerable<TargetInfo> Targets(PipelineOptions options) =>
        TelemetryWriter.Read(options.TelemetryRoot!, TelemetryTables.Target, "100-1.", TelemetryJsonContext.Default.TargetInfo);

    private sealed class FakeMsBuild : IMsBuildRunner
    {
        public int RestoreExitCode { get; init; }

        public int BuildExitCode { get; init; }

        public int PublishExitCode { get; init; }

        public TimeSpan? PublishCpuTime { get; init; }

        public string? PerformanceLog { get; init; }

        public List<string> Calls { get; } = [];

        public ProcessResult Restore(string repositoryRoot, IEnumerable<string> projectFullPaths, string configuration, string solutionPath, MsBuildLogs logs) =>
            Result("restore", RestoreExitCode);

        public ProcessResult Build(
            string repositoryRoot,
            IEnumerable<string> projectFullPaths,
            string configuration,
            string solutionPath,
            IReadOnlyDictionary<string, string> defaultProperties,
            MsBuildLogs logs,
            BuildSlot? slot)
        {
            if (PerformanceLog is not null)
                TestFactory.WriteFile(logs.PerformanceLogPath, PerformanceLog);

            return Result(slot is null ? "build" : $"build {slot.Name} with {slot.Cores} core(s)", BuildExitCode);
        }

        public ProcessResult Pack(string repositoryRoot, string projectFullPath, IReadOnlyDictionary<string, string> defaultProperties, string outputDirectory, MsBuildLogs logs) =>
            Result($"pack {Path.GetFileNameWithoutExtension(projectFullPath)}", 0);

        public ProcessResult Publish(
            string repositoryRoot,
            string projectFullPath,
            IReadOnlyDictionary<string, string> defaultProperties,
            string outputDirectory,
            MsBuildLogs logs,
            string? targetFramework) =>
            Result(
                targetFramework is null
                    ? $"publish {Path.GetFileNameWithoutExtension(projectFullPath)}"
                    : $"publish {Path.GetFileNameWithoutExtension(projectFullPath)} {targetFramework} into {Path.GetFileName(outputDirectory)}",
                PublishExitCode,
                PublishCpuTime);

        private ProcessResult Result(string call, int exitCode, TimeSpan? cpuTime = null)
        {
            Calls.Add(call);
            return new ProcessResult(exitCode, "", new ResourceUsage(TimeSpan.FromSeconds(1), cpuTime, null));
        }
    }
}
