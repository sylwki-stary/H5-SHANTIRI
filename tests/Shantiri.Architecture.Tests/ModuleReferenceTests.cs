using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Shantiri.Architecture.Tests;

/// <summary>Pilnuje podziału z docs/ARCHITECTURE.md: moduły łączy Core, a składa je Host.</summary>
public class ModuleReferenceTests
{
    private static readonly Dictionary<string, string[]> AllowedReferences = new()
    {
        ["Core"] = [],
        ["Themes"] = [],
        ["GUI"] = ["Core", "Themes"],
    };

    public static TheoryData<string> Projects => [.. ReadProjects().Keys.Where(name => name != "Host")];

    [Fact]
    public void Source_contains_only_the_agreed_projects()
    {
        Assert.Equal(["Animation", "Assets", "Core", "GUI", "Host", "Render", "Themes"],
            ReadProjects().Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Project_references_only_what_the_architecture_allows(string project)
    {
        var allowed = AllowedReferences.GetValueOrDefault(project, ["Core"]);

        Assert.Empty(ReadProjects()[project].Except(allowed));
    }

    [Fact]
    public void Host_references_every_project_except_themes()
    {
        var projects = ReadProjects();
        var expected = projects.Keys.Where(name => name is not ("Host" or "Themes")).Order();

        Assert.Equal(expected, projects["Host"].Order());
    }

    [Fact]
    public void Colors_are_written_only_in_themes()
    {
        var offenders = new[] { "GUI", "Host" }
            .SelectMany(name => Directory.GetFiles(Path.Combine(SourceDirectory(), $"Shantiri.{name}"), "*.xaml", SearchOption.AllDirectories))
            .Where(path => Regex.IsMatch(File.ReadAllText(path), "\"#[0-9A-Fa-f]{3,8}\""));

        Assert.Empty(offenders);
    }

    private static Dictionary<string, string[]> ReadProjects() =>
        Directory.GetFiles(SourceDirectory(), "Shantiri.*.csproj", SearchOption.AllDirectories)
            .ToDictionary(ShortName, path => XDocument.Load(path)
                .Descendants("ProjectReference")
                .Select(reference => ShortName(reference.Attribute("Include")!.Value))
                .ToArray());

    private static string ShortName(string path) =>
        Path.GetFileNameWithoutExtension(path.Replace('\\', '/'))["Shantiri.".Length..];

    private static string SourceDirectory([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src"));
}
