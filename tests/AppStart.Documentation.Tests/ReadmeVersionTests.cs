using System.Text.RegularExpressions;

namespace AppStart.Documentation.Tests;

// spec: add-readme-version-gate/release "README names the released version", scenario "Version line missing or duplicated".
// The release gate build/Test-ReadmeVersion.ps1 uses the same pattern; it can only work if the line exists exactly once.
public partial class ReadmeVersionTests
{
    [GeneratedRegex(@"\*\*Current version: \[(v\d+\.\d+\.\d+)\]\(https://github\.com/[^)]+/releases/latest\)\*\*")]
    private static partial Regex VersionLine();

    [Fact]
    public void Readme_contains_exactly_one_version_line()
    {
        var readme = File.ReadAllText(FindReadme());

        var matches = VersionLine().Matches(readme);

        Assert.True(matches.Count == 1,
            $"README.md must contain exactly one line '**Current version: [vX.Y.Z](https://github.com/<owner>/<repo>/releases/latest)**', found {matches.Count}.");
    }

    [Fact]
    public void Gate_script_uses_the_same_pattern()
    {
        var script = File.ReadAllText(Path.Combine(Path.GetDirectoryName(FindReadme())!, "build", "Test-ReadmeVersion.ps1"));

        Assert.Contains($"$pattern = '{VersionLine()}'", script, StringComparison.Ordinal);
    }

    private static string FindReadme()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var readme = Path.Combine(dir.FullName, "README.md");
            if (File.Exists(readme) && File.Exists(Path.Combine(dir.FullName, "AppStart.slnx")))
            {
                return readme;
            }
        }

        throw new InvalidOperationException("README.md of the repository not found above " + AppContext.BaseDirectory);
    }
}
