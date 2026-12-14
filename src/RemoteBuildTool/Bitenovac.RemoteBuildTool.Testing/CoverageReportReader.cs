using System.Xml.Linq;
using Bitenovac.RemoteBuildTool.Core.Coverage;

namespace Bitenovac.RemoteBuildTool.Testing;

/// <summary>
/// Provides methods for reading a merged Cobertura report into one measurement per package.
/// </summary>
/// <remarks>
/// A package name is the name under which a toolchain reports a project's code.
/// </remarks>
internal static class CoverageReportReader
{
    public static IReadOnlyDictionary<string, CoverageMeasurement> Read(string mergedReportPath)
    {
        var document = XDocument.Load(mergedReportPath);
        var measurements = new Dictionary<string, CoverageMeasurement>();

        foreach (var package in document.Descendants("package"))
        {
            var name = (string?)package.Attribute("name");
            if (string.IsNullOrEmpty(name))
                continue;

            var lineRate = (double?)package.Attribute("line-rate") ?? 0;
            var branchRate = (double?)package.Attribute("branch-rate") ?? 0;

            measurements[name] = new CoverageMeasurement(lineRate * 100, branchRate * 100);
        }

        return measurements;
    }

    /// <summary>
    /// Reads a merged Cobertura report into one detail per package: its rates, and where it is not covered.
    /// </summary>
    /// <param name="mergedReportPath">The merged report.</param>
    /// <returns>The details, in the report's order. A package without a name is left out.</returns>
    public static IReadOnlyList<CoverageDetail> ReadDetails(string mergedReportPath)
    {
        var document = XDocument.Load(mergedReportPath);
        var details = new List<CoverageDetail>();

        foreach (var package in document.Descendants("package"))
        {
            var name = (string?)package.Attribute("name");
            if (string.IsNullOrEmpty(name))
                continue;

            var lines = package.Descendants("class")
                .SelectMany(type => type.Elements("lines").Elements("line").Select(line => (File: (string?)type.Attribute("filename"), Line: line)))
                .ToList();

            details.Add(new CoverageDetail(
                name,
                ((double?)package.Attribute("line-rate") ?? 0) * 100,
                ((double?)package.Attribute("branch-rate") ?? 0) * 100,
                [.. lines
                    .Where(line => (int?)line.Line.Attribute("hits") == 0)
                    .Select(line => $"{line.File}:{(string?)line.Line.Attribute("number")}")
                    .Distinct()
                    .Order(StringComparer.Ordinal)],
                [.. lines
                    .Where(line => IsPartlyCovered(line.Line))
                    .Select(line => $"{line.File}:{(string?)line.Line.Attribute("number")} ({(string?)line.Line.Attribute("condition-coverage")})")
                    .Distinct()
                    .Order(StringComparer.Ordinal)]));
        }

        return details;
    }

    private static bool IsPartlyCovered(XElement line)
    {
        var condition = (string?)line.Attribute("condition-coverage");
        return (int?)line.Attribute("hits") > 0 && condition is not null && !condition.StartsWith("100%", StringComparison.Ordinal);
    }
}

/// <summary>
/// Represents the coverage of one package of a merged report, and where it is not covered.
/// </summary>
/// <param name="Package">The name the project's code is reported under.</param>
/// <param name="LinePercent">The line coverage, from 0 to 100.</param>
/// <param name="BranchPercent">The branch coverage, from 0 to 100.</param>
/// <param name="UncoveredLines">Each line no test ran, as <c>file:line</c>.</param>
/// <param name="PartlyCoveredBranches">Each line whose conditions were not all taken, as <c>file:line (coverage)</c>.</param>
internal sealed record CoverageDetail(
    string Package,
    double LinePercent,
    double BranchPercent,
    IReadOnlyList<string> UncoveredLines,
    IReadOnlyList<string> PartlyCoveredBranches);
