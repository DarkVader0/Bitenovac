namespace Bitenovac.RemoteBuildTool.Testing.Unit.Tests;

public sealed class CoverageReportReaderTests
{
    private const int Precision = 6;

    [Fact]
    public void Read_ShouldReturnNothing_WhenTheReportNamesNoPackages()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), "<coverage/>");

        // Act
        var measurements = CoverageReportReader.Read(report);

        // Assert
        Assert.Empty(measurements);
    }

    [Fact]
    public void Read_ShouldScaleRatesToPercentages_WhenAPackageIsMeasured()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), """
            <coverage>
              <packages>
                <package name="Bitenovac.RemoteBuildTool.Core" line-rate="0.9375" branch-rate="0.8125"/>
              </packages>
            </coverage>
            """);

        // Act
        var measurements = CoverageReportReader.Read(report);

        // Assert
        var measurement = measurements["Bitenovac.RemoteBuildTool.Core"];
        Assert.Equal(93.75, measurement.LinePercent, Precision);
        Assert.Equal(81.25, measurement.BranchPercent, Precision);
    }

    [Fact]
    public void Read_ShouldMeasureZero_WhenAPackageDeclaresNoRates()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), """
            <coverage>
              <packages>
                <package name="Bitenovac.RemoteBuildTool"/>
              </packages>
            </coverage>
            """);

        // Act
        var measurements = CoverageReportReader.Read(report);

        // Assert
        var measurement = measurements["Bitenovac.RemoteBuildTool"];
        Assert.Equal(0, measurement.LinePercent, Precision);
        Assert.Equal(0, measurement.BranchPercent, Precision);
    }

    [Theory]
    [InlineData("""<package line-rate="1" branch-rate="1"/>""")]
    [InlineData("""<package name="" line-rate="1" branch-rate="1"/>""")]
    public void Read_ShouldSkipThePackage_WhenItHasNoUsableName(string package)
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(
            directory.Combine("Cobertura.xml"),
            $"<coverage><packages>{package}</packages></coverage>");

        // Act
        var measurements = CoverageReportReader.Read(report);

        // Assert
        Assert.Empty(measurements);
    }

    [Fact]
    public void Read_ShouldReturnOneMeasurementPerPackage_WhenSeveralAreMerged()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), """
            <coverage>
              <packages>
                <package name="A" line-rate="1" branch-rate="1"/>
                <package name="B" line-rate="0.5" branch-rate="0.25"/>
              </packages>
            </coverage>
            """);

        // Act
        var measurements = CoverageReportReader.Read(report);

        // Assert
        Assert.Equal(2, measurements.Count);
        Assert.Equal(100, measurements["A"].LinePercent, Precision);
        Assert.Equal(25, measurements["B"].BranchPercent, Precision);
    }

    [Fact]
    public void ReadDetails_ShouldNameEachUncoveredLineAndPartlyCoveredBranch_WhenAPackageHasGaps()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), """
            <coverage>
              <packages>
                <package name="A" line-rate="0.75" branch-rate="0.5">
                  <classes>
                    <class name="A.First" filename="src/A/First.cs">
                      <methods>
                        <method name="Run">
                          <lines>
                            <line number="9" hits="0" branch="false"/>
                          </lines>
                        </method>
                      </methods>
                      <lines>
                        <line number="9" hits="0" branch="false"/>
                        <line number="5" hits="2" branch="false"/>
                        <line number="7" hits="2" branch="true" condition-coverage="50% (1/2)"/>
                        <line number="8" hits="2" branch="true" condition-coverage="100% (2/2)"/>
                        <line number="12" hits="0" branch="true" condition-coverage="0% (0/2)"/>
                      </lines>
                    </class>
                    <class name="A.First/Nested" filename="src/A/First.cs">
                      <lines>
                        <line number="9" hits="0" branch="false"/>
                      </lines>
                    </class>
                  </classes>
                </package>
              </packages>
            </coverage>
            """);

        // Act
        var detail = Assert.Single(CoverageReportReader.ReadDetails(report));

        // Assert
        Assert.Equal("A", detail.Package);
        Assert.Equal(75, detail.LinePercent, Precision);
        Assert.Equal(50, detail.BranchPercent, Precision);
        Assert.Equal(["src/A/First.cs:12", "src/A/First.cs:9"], detail.UncoveredLines);
        Assert.Equal(["src/A/First.cs:7 (50% (1/2))"], detail.PartlyCoveredBranches);
    }

    [Fact]
    public void ReadDetails_ShouldMeasureZeroAndLeaveOutThePackageWithoutAName_WhenTheReportDeclaresNeither()
    {
        // Arrange
        using var directory = TestFactory.Directory();
        var report = TestFactory.WriteFile(directory.Combine("Cobertura.xml"), """
            <coverage>
              <packages>
                <package line-rate="1" branch-rate="1"/>
                <package name="B"/>
              </packages>
            </coverage>
            """);

        // Act
        var detail = Assert.Single(CoverageReportReader.ReadDetails(report));

        // Assert
        Assert.Equal("B", detail.Package);
        Assert.Equal(0, detail.LinePercent, Precision);
        Assert.Equal(0, detail.BranchPercent, Precision);
        Assert.Empty(detail.UncoveredLines);
        Assert.Empty(detail.PartlyCoveredBranches);
    }
}
