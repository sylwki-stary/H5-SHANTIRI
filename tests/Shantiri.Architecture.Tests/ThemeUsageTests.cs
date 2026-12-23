using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Shantiri.Architecture.Tests;

/// <summary>Pilnuje, żeby wygląd był tylko w Themes, a okna używały kluczy, które tam istnieją.</summary>
public class ThemeUsageTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] AppearanceAttributes =
        ["Foreground", "Background", "BorderBrush", "Fill", "Stroke", "CaretBrush", "FontFamily", "FontSize", "FontWeight"];

    [Fact]
    public void Windows_do_not_set_colors_or_fonts_directly()
    {
        var literals = ReadXaml("GUI", "Host")
            .SelectMany(file => file.Document.Descendants().SelectMany(element => AppearanceValues(element).Select(value => $"{file.Name}: {value}")))
            .Where(entry => !entry.EndsWith("Transparent", StringComparison.Ordinal));

        Assert.Empty(literals);
    }

    // Brakujący klucz DynamicResource nie daje błędu w WPF: kontrolka po cichu traci styl.
    [Fact]
    public void Every_theme_key_exists()
    {
        var defined = ReadXaml("Themes", "GUI")
            .SelectMany(file => file.Document.Descendants().Attributes(Xaml + "Key").Select(key => key.Value))
            .ToHashSet();
        var missing = ReadXaml("Themes", "GUI")
            .SelectMany(file => Regex.Matches(file.Document.ToString(), @"\{(?:Dynamic|Static)Resource (\w+)\}")
                .Select(match => match.Groups[1].Value)
                .Where(key => !defined.Contains(key))
                .Select(key => $"{file.Name}: {key}"));

        Assert.NotEmpty(defined);
        Assert.Empty(missing);
    }

    private static IEnumerable<string> AppearanceValues(XElement element)
    {
        foreach (var name in AppearanceAttributes)
            if (element.Attribute(name)?.Value is { } value && !value.StartsWith('{'))
                yield return $"{name}={value}";

        if (element.Name.LocalName == "Setter" && AppearanceAttributes.Contains(element.Attribute("Property")?.Value)
            && element.Attribute("Value")?.Value is { } setter && !setter.StartsWith('{'))
            yield return $"{element.Attribute("Property")!.Value}={setter}";
    }

    private static IEnumerable<(string Name, XDocument Document)> ReadXaml(params string[] projects) =>
        projects.SelectMany(project => Directory.GetFiles(Path.Combine(SourceDirectory(), $"Shantiri.{project}"), "*.xaml", SearchOption.AllDirectories))
            .Select(path => (Path.GetFileName(path), XDocument.Load(path)));

    private static string SourceDirectory([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src"));
}
