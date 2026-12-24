using System.Text;

namespace Shantiri.Core;

/// <summary>Zamienia wynik sprawdzenia gry na dwa teksty: krótki raport z przykładami i pełną listę.</summary>
public static class GameCheckReport
{
    private const int Examples = 8;

    public static string CreateSummary(GameCheckResult result, IResourceLibrary library, TimeSpan time)
    {
        var text = new StringBuilder();
        text.AppendLine("SHANTIRI: sprawdzenie plików gry");
        text.AppendLine();
        text.AppendLine($"Plików: {library.Files.Count:N0}. Modeli i scen: {result.Models:N0}. Animacji na modelach: {result.Animations:N0}. Obrazów: {result.Pictures:N0}. Modeli po eksporcie i imporcie: {result.Exchanges:N0}. Czas: {time:hh\\:mm\\:ss}.");
        text.AppendLine($"Źródła: {string.Join(", ", library.Sources.Select(source => source.Name))}");
        text.AppendLine("Liczba w nawiasie to liczba plików, w których widać dany problem. Pod nią jest kilka przykładów, a wszystkie są w pliku wszystko.txt.");
        foreach (var problem in library.Problems)
            text.AppendLine($"Archiwum: {problem}");

        foreach (var kind in Enum.GetValues<GameCheckKind>())
        {
            var findings = result.Findings.Where(finding => finding.Kind == kind).ToArray();
            text.AppendLine();
            text.AppendLine($"=== {NameKind(kind)} (plików: {CountFiles(findings):N0}) ===");
            foreach (var group in findings.GroupBy(finding => NameGroup(finding.Text)).OrderByDescending(CountFiles))
            {
                text.AppendLine();
                text.AppendLine($"[{CountFiles(group):N0}] {group.Key}");
                foreach (var finding in group.DistinctBy(finding => finding.Text).Take(Examples))
                    text.AppendLine($"    {Describe(finding)}");
            }
        }

        text.AppendLine();
        text.AppendLine("=== Rodzaje plików: ile ich jest i ile program umie pokazać ===");
        text.AppendLine("Pozostałe widać w programie tylko jako listę pól albo nazwę.");
        text.AppendLine();
        foreach (var type in result.Types)
            text.AppendLine($"{type.Count,8:N0} {type.Shown,8:N0}  {type.Name}");

        text.AppendLine();
        text.AppendLine("=== Najdłużej sprawdzane ===");
        text.AppendLine();
        foreach (var (file, taken) in result.Slowest)
            text.AppendLine($"{taken.TotalSeconds,8:0.0} s  {file.Path}");
        return text.ToString();
    }

    /// <summary>Każda uwaga w osobnym wierszu: rodzaj, plik, wygląd albo animacja i opis, rozdzielone tabulatorem.</summary>
    public static string CreateList(GameCheckResult result) => string.Concat(result.Findings.Select(finding =>
        $"{NameKind(finding.Kind)}\t{finding.File.Path}{NameMod(finding.File)}\t{finding.Where}\t{Clean(finding.Text)}{Environment.NewLine}"));

    private static string NameKind(GameCheckKind kind) => kind switch
    {
        GameCheckKind.Failure => "Błędy programu",
        GameCheckKind.Unread => "Nieodczytane",
        GameCheckKind.MissingInGame => "Braki w plikach gry",
        _ => "Uwagi do podglądu",
    };

    private static int CountFiles(IEnumerable<GameCheckFinding> findings) => findings.Select(finding => finding.File).Distinct().Count();

    // Po dwukropku są nazwy plików, a liczby zależą od pliku. Bez nich te same problemy trafiają do jednej grupy.
    private static string NameGroup(string text)
    {
        text = Clean(text);
        var end = text.Contains("Exception: ", StringComparison.Ordinal) ? -1 : text.IndexOf(": ", StringComparison.Ordinal);
        return string.Concat((end < 0 ? text : text[..end]).Select(c => char.IsAsciiDigit(c) ? '#' : c));
    }

    private static string Describe(GameCheckFinding finding) =>
        $"{finding.File.Path}{NameMod(finding.File)}{(finding.Where.Length == 0 ? "" : $" ({finding.Where})")}: {Clean(finding.Text)}";

    /// <summary>Błąd w modzie albo mapie użytkownika nie jest błędem gry.</summary>
    private static string NameMod(ResourceFile file) => file.Winner.Source is { Kind: not ResourceSourceKind.Archive, Name: var name } ? $" [{name}]" : "";

    private static string Clean(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');
}
