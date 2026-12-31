using System.Text.RegularExpressions;
using Finance.Api.Domain.Returns;

namespace Finance.Api.Tests.Unit;

/// <summary>
/// 008's definition of done: no binary floating point anywhere in the returns module,
/// locals included; and 026's, for the comparison built on it. Reflection covers declared
/// members; the source scan covers locals, casts and <c>System.Math</c>'s floating-point functions.
/// </summary>
public sealed partial class ReturnsTypesTests
{
    private static readonly string[] Namespaces =
    [
        "Finance.Api.Domain.Returns", "Finance.Api.Application.Returns", "Finance.Api.Domain.Compare", "Finance.Api.Application.Compare",
    ];

    private static readonly string[] Folders =
    [
        Path.Combine("Domain", "Returns"), Path.Combine("Application", "Returns"),
        Path.Combine("Domain", "Compare"), Path.Combine("Application", "Compare"),
    ];

    [Fact]
    public void No_returns_type_declares_a_double_or_a_float()
    {
        var types = typeof(Rate).Assembly.GetTypes().Where(type => Namespaces.Contains(type.Namespace)).ToList();

        Assert.Contains(typeof(BenchmarkAccumulator), types);
        Assert.Contains(typeof(Domain.Compare.SeriesComparison), types);
        Assert.Empty(FloatingPointMembers.In(types));
    }

    [Fact]
    public void No_returns_source_file_mentions_a_floating_point_type_outside_comments()
    {
        var files = Folders.SelectMany(folder =>
                Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot(), "api", folder), "*.cs", SearchOption.AllDirectories))
            .Append(Path.Combine(TestPaths.RepositoryRoot(), "api", "Endpoints", "ReturnsEndpoints.cs"))
            .Append(Path.Combine(TestPaths.RepositoryRoot(), "api", "Endpoints", "CompareEndpoints.cs"))
            .ToList();

        Assert.Contains(files, file => file.EndsWith("DecimalMath.cs", StringComparison.Ordinal));
        Assert.Contains(files, file => file.EndsWith("ReturnsQueries.cs", StringComparison.Ordinal));
        Assert.Contains(files, file => file.EndsWith("SeriesComparison.cs", StringComparison.Ordinal));
        var offenders = files
            .SelectMany(file => File.ReadLines(file).Select((line, number) => (file, number, code: Comment().Replace(PlainText().Replace(line, ""), ""))))
            .Where(line => FloatingPoint().IsMatch(line.code))
            .Select(line => $"{Path.GetFileName(line.file)}:{line.number + 1}: {line.code.Trim()}");

        Assert.Empty(offenders);
    }

    [GeneratedRegex(@"//.*$")]
    private static partial Regex Comment();

    /// <summary>A period such as "30d" is text. An interpolated string may hold code, so it stays.</summary>
    [GeneratedRegex(@"(?<!\$)""[^""]*""")]
    private static partial Regex PlainText();

    [GeneratedRegex(@"\b(double|float|Half|Single|Double)\b|\bMath\.(Pow|Exp|Log|Log10|Sqrt|Cbrt)\b|\d(d|f|D|F)\b")]
    private static partial Regex FloatingPoint();
}
