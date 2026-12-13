using Bitenovac.RemoteBuildTool.Telemetry;
using DuckDB.NET.Data;

namespace Bitenovac.RemoteBuildTool.Service.Unit.Tests;

public sealed class TelemetryCompactorTests
{
    private static readonly DateOnly Today = new(2026, 10, 14);

    private static readonly DateTimeOffset Yesterday = new(2026, 10, 13, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Compact_ShouldTurnEarlierDaysIntoParquetAndKeepTodayRaw_WhenBothHaveRecords()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        WriteStage(root, "1-1", Yesterday);
        WriteStage(root, "2-1", Today.ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc));

        // Act
        var compacted = TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.Equal(["stage 2026-10-13"], compacted);
        Assert.False(Directory.Exists(Path.Combine(root, "stage", "date=2026-10-13")));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(root, "parquet", "stage", "date=2026-10-13"), "*.parquet"));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(root, "stage", "date=2026-10-14"), "*.jsonl"));
        Assert.Equal(["1-1", "2-1"], Query(root, "SELECT BuildId FROM stage ORDER BY BuildId"));
    }

    [Fact]
    public void Compact_ShouldGiveEveryTableAnEmptyView_WhenNothingWasRecorded()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");

        // Act
        var compacted = TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.Empty(compacted);
        Assert.Equal(["0"], Query(root, "SELECT count(*) FROM build"));
        Assert.Equal(["0"], Query(root, "SELECT count(*) FROM flaky_tests"));
        Assert.Equal(["0"], Query(root, "SELECT count(*) FROM build_stages('1-1')"));
        Assert.Equal(["0"], Query(root, "SELECT count(*) FROM coverage_gaps('1-1')"));
        Assert.Equal(["0"], Query(root, "SELECT count(*) FROM deployment_current"));
    }

    [Fact]
    public void Compact_ShouldKeepWhatItCompactedAndSkipAnEmptyDay_WhenItRunsAgain()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        WriteStage(root, "1-1", Yesterday);
        TelemetryCompactor.Compact(root, Today);
        Directory.CreateDirectory(Path.Combine(root, "stage", "date=2026-10-14"));

        // Act
        var compacted = TelemetryCompactor.Compact(root, Today.AddDays(1));

        // Assert
        Assert.Empty(compacted);
        Assert.Equal(["1-1"], Query(root, "SELECT BuildId FROM stage"));
    }

    [Fact]
    public void Compact_ShouldFinishWhatAStoppedRunMovedAside_WhenItRunsAgain()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        WriteStage(root, "1-1", Yesterday);
        var raw = Path.Combine(root, "stage", "date=2026-10-13");
        var compacting = Path.Combine(root, "stage", ".compacting-2026-10-13");
        Directory.Move(raw, compacting);

        // Act
        var compacted = TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.Equal(["stage 2026-10-13"], compacted);
        Assert.False(Directory.Exists(compacting));
        Assert.Equal(["1-1"], Query(root, "SELECT BuildId FROM stage"));
    }

    [Fact]
    public void Compact_ShouldReadAFieldItDoesNotKnowAsNothing_WhenARecordHasOne()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        TestFactory.WriteFile(Path.Combine(root, "test", "date=2026-10-13", "1-1.test.m.x.jsonl"),
            """{"BuildId":"1-1","Project":"p","TestName":"t","Outcome":"Passed","Later":7}""" + "\n");

        // Act
        TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.Equal(["t Passed"], Query(root, "SELECT TestName || ' ' || Outcome FROM test"));
    }

    [Fact]
    public void Compact_ShouldAnswerTheCoverageQueries_WhenARunRecordedItsCoverage()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        WriteCoverage(root, "1-1", Yesterday, 90, ["src/A/A.cs:9"], ["src/A/A.cs:7 (50% (1/2))"]);
        WriteCoverage(root, "2-1", Yesterday.AddHours(1), 100, [], []);

        // Act
        var compacted = TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.Equal(["coverage 2026-10-13"], compacted);
        Assert.Equal(["2-1 100 0"], Query(root, "SELECT BuildId || ' ' || CAST(LinePercent AS INTEGER) || ' ' || UncoveredLines FROM coverage_latest"));
        Assert.Equal(["90"], Query(root, "SELECT CAST(LowestLinePercent AS INTEGER) FROM coverage_history"));
        Assert.Equal(["branch src/A/A.cs:7 (50% (1/2))", "line src/A/A.cs:9"], Query(root, "SELECT Kind || ' ' || Location FROM coverage_gaps('1-1')"));
    }

    [Fact]
    public void Compact_ShouldAnswerTheDeploymentQueriesAndLeaveTheLedgerRaw_WhenDeploymentsWereRecorded()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var root = directory.Combine("telemetry");
        WriteStage(root, "1-1", Yesterday);
        var ledger = TestFactory.WriteFile(Path.Combine(root, "deployment", "date=2026-10-13", "ledger.jsonl"), string.Join('\n',
            Deployment("staging", "2026.10.13.001", "succeeded", null, "2026-10-13T10:00:00Z"),
            Deployment("staging", "2026.10.13.002", "failed", "staging does not serve drop 2026.10.13.002", "2026-10-13T11:00:00Z"),
            Deployment("staging", "2026.10.13.001", "succeeded", null, "2026-10-13T11:05:00Z"),
            Deployment("github-pages", "2026.10.13.001", "succeeded", null, "2026-10-13T12:00:00Z")) + "\n");

        // Act
        TelemetryCompactor.Compact(root, Today);

        // Assert
        Assert.True(File.Exists(ledger));
        Assert.False(Directory.Exists(Path.Combine(root, "parquet", "deployment")));
        Assert.Equal(["github-pages 2026.10.13.001 succeeded", "staging 2026.10.13.001 succeeded"], Query(root, "SELECT Target || ' ' || DropVersion || ' ' || LastResult FROM deployment_current"));
        Assert.Equal(["github-pages 1 0", "staging 3 1"], Query(root, "SELECT Target || ' ' || Deployments || ' ' || Failed FROM deployments_per_day"));
        Assert.Equal(["2026.10.13.002 2026.10.13.001"], Query(root, "SELECT FailedDropVersion || ' ' || RolledBackToDropVersion FROM deployment_rollbacks"));
        Assert.Equal(["staging 2026.10.13.001", "github-pages 2026.10.13.001"], Query(root, "SELECT Target || ' ' || DropVersion FROM deployment_lead_times"));
    }

    private static string Deployment(string target, string drop, string result, string? error, string time) =>
        $$"""{"SchemaVersion":1,"Target":"{{target}}","Kind":"app","Artifact":"Web","Version":null,"Drop":"{{drop}}","Sha":"abc","Fingerprint":null,"Result":"{{result}}","Error":{{(error is null ? "null" : $"\"{error}\"")}},"Time":"{{time}}","Machine":"host-1","BuildId":"9-1"}""";

    private static void WriteCoverage(string root, string buildId, DateTimeOffset time, double linePercent, IReadOnlyList<string> uncoveredLines, IReadOnlyList<string> partlyCoveredBranches) =>
        TelemetryWriter.Write(root, TelemetryTables.Coverage, $"{buildId}.test-Debug.host-1", time,
            [
                new CoverageInfo
                {
                    BuildId = buildId,
                    Queue = "PR",
                    Project = "A",
                    LinePercent = linePercent,
                    BranchPercent = 100,
                    UncoveredLines = uncoveredLines,
                    PartlyCoveredBranches = partlyCoveredBranches,
                    Time = time,
                },
            ],
            TelemetryJsonContext.Default.CoverageInfo);

    private static void WriteStage(string root, string buildId, DateTimeOffset start) =>
        TelemetryWriter.Write(root, TelemetryTables.Stage, $"{buildId}.plan.host-1", start,
            [
                new StageInfo
                {
                    BuildId = buildId,
                    Queue = "PR",
                    Pool = "docker",
                    Machine = "host-1",
                    Stage = "plan",
                    StartTime = start,
                    EndTime = start.AddSeconds(5),
                    DurationMS = 5000,
                    Succeeded = true,
                },
            ],
            TelemetryJsonContext.Default.StageInfo);

    private static List<string> Query(string root, string sql)
    {
        using var connection = new DuckDBConnection($"Data Source={Path.Combine(root, TelemetryCompactor.DatabaseFileName)};ACCESS_MODE=READ_ONLY");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();

        var rows = new List<string>();
        while (reader.Read())
            rows.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);

        return rows;
    }
}
