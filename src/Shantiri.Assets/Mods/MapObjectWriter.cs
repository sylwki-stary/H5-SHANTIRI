using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Database;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>
/// Zapisuje własny obiekt mapy. Opis jest kopią szablonu, w której zmieniają się tylko podmienione pola, więc pola nieznane programowi zostają.
/// Obok są nazwa i opis, a osobny plik AdvMapObjectLink wystawia obiekt na listę edytora map.
/// </summary>
internal sealed class MapObjectWriter(ResourceLibrary library, MapObjectDesign design)
{
    // Założenie, nieopisane w badaniach: edytor map bierze listę obiektów z plików w tym folderze. Tak są ułożone wszystkie obiekty gry.
    private const string LinkFolder = "MapObjects/_(AdvMapObjectLink)/Shantiri";
    private const string NameFile = "Name.txt", DescriptionFile = "Description.txt";

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

    public MapObjectFiles Write()
    {
        var path = FindPath();
        _files[path] = []; // Najważniejszy plik jest pierwszy.
        var slash = path.LastIndexOf('/');
        var folder = path[..slash];
        var text = new XdbText(design.File, design.IsBlank ? WriteBlank() : library.Read(design.File, bytes => bytes));
        foreach (var field in design.ChangedFields)
            Set(text, field.Name, WriteField(field));
        // Przywrócone pole jest tym samym co w szablonie, a wyjęte zapisuje się jako puste, więc usuwać nie ma czego.
        WriteTexts(text, folder);
        _files[path] = text.Write(keepsFolder: path.Equals(design.File.Path, StringComparison.OrdinalIgnoreCase));
        WriteLink(path, path[(slash + 1)..].Split('.')[0]);
        return new(path, _files, [.. FindSources().Distinct().Order(StringComparer.OrdinalIgnoreCase)]);
    }

    private string FindPath()
    {
        // Mapa zapisuje ścieżkę obiektu, więc nowa nazwa nie może jej zmienić.
        if (design.IsOwn)
            return design.File.Path;
        var given = design.FileName.Trim() is { Length: > 0 } project ? project : design.Name.Trim();
        if (given.Length == 0)
            throw new InvalidDataException("Obiekt nie ma nazwy.");
        // Kropka oddziela w nazwie pliku typ obiektu.
        var name = ModelEdits.Clean(given).Replace('.', '_');
        var folder = $"{MapObjectDesign.Folder}/{name}";
        if (library.Files.FirstOrDefault(file => file.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) && MapObjectDesign.IsOwnFile(file)) is { } taken)
            throw new InvalidDataException($"Masz już obiekt zapisany jako {taken.Path}. Otwórz go z listy własnych obiektów albo zmień nazwę projektu.");
        return $"{folder}/{name}.({design.Template.Type}).xdb";
    }

    /// <summary>Nazwa i opis to dwa pierwsze teksty. Pozostałych program nie zna, więc zostają.</summary>
    // H5-Render: docs/pseudocode/adventure-buildings.md, VA 00CE14D0
    private void WriteTexts(XdbText text, string folder)
    {
        var name = design.Name.Trim();
        var description = design.Description.Trim();
        if ((name, description) == design.OldTexts)
            return;
        var old = text.Root.Children.FirstOrDefault(child => child.Name == MapObjectDesign.TextsField)?.Children ?? [];
        var items = new StringBuilder();
        for (var i = 0; i < Math.Max(2, old.Count); i++)
            items.Append("\t\t").Append(i switch
            {
                0 when name != design.OldTexts.Name => WriteText(NameFile, name),
                1 when description != design.OldTexts.Description => WriteText(DescriptionFile, description),
                _ when i < old.Count && !string.IsNullOrEmpty(old[i].Href) => MakeAbsolute(old[i].Href!),
                _ => "<Item href=\"\"/>",
            }).Append("\r\n");
        Set(text, MapObjectDesign.TextsField, $"<{MapObjectDesign.TextsField}>\r\n{items}\t</{MapObjectDesign.TextsField}>");

        string WriteText(string file, string content)
        {
            if (content.Length == 0)
                return "<Item href=\"\"/>";
            // Teksty gry są w UTF-16 ze znacznikiem na początku. H5-Render: docs/pseudocode/screens-tools-code.md
            _files[$"{folder}/{file}"] = [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(content.ReplaceLineEndings("\r\n"))];
            return $"<Item href=\"/{XdbText.Encode($"{folder}/{file}")}\"/>";
        }

        string MakeAbsolute(string href)
        {
            var (path, _, fragment) = text.Split(href);
            return $"<Item href=\"/{XdbText.Encode(path + fragment)}\"/>";
        }
    }

    private void WriteLink(string path, string name)
    {
        var target = $"{LinkFolder}/{name}.(AdvMapObjectLink).xdb";
        if (library.GetFile(target) is not null)
            return; // Wskazuje ścieżkę obiektu, a ona się nie zmienia.
        // Obrazek na liście edytora jest osobnym plikiem, więc nowy obiekt pożycza go od szablonu. Losowej grupy nie, bo wtedy
        // edytor rozrzucałby obiekt po cudzych mapach.
        var icon = library.GetUsers(design.File).Where(user => user.ObjectType == "AdvMapObjectLink")
            .Select(user => SceneReader.TryRead(() => library.ReadObject(user))?.Text("IconFile")).FirstOrDefault(text => !string.IsNullOrEmpty(text));
        var type = design.Template.Type;
        _files[target] = Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <AdvMapObjectLink>
            	<Link href="/{path}#xpointer(/{type})"/>
            	<RndGroup/>
            	<IconFile>{EffectWriter.Escape(icon ?? "")}</IconFile>
            	<HideInEditor>false</HideInEditor>
            </AdvMapObjectLink>

            """.ReplaceLineEndings("\r\n"));
    }

    private static void Set(XdbText text, string name, string element)
    {
        var old = text.Root.Children.FirstOrDefault(child => child.Name == name);
        text.SetChild(text.Root, old, old is null ? $"\t{element}\r\n" : element);
    }

    private byte[] WriteBlank() => Encoding.UTF8.GetBytes(
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<{design.Template.Type}>\r\n{string.Concat(design.Template.Fields.Select(field => $"\t{WriteField(field)}\r\n"))}</{design.Template.Type}>\r\n");

    private static string WriteField(ResourceField field) => WriteField(field, 1);

    /// <param name="depth">Tablica ma każdy element w osobnym wierszu, a struktura mieści się w jednym.</param>
    private static string WriteField(ResourceField field, int depth) => field.Link is { } link ? $"<{field.Name} href=\"/{XdbText.Encode(link.Path)}{link.Fragment}\"/>"
        : field.Fields.Any(item => item.Name == "Item") ? $"<{field.Name}>\r\n{string.Concat(field.Fields.Select(item => $"{new string('\t', depth + 1)}{WriteField(item, depth + 1)}\r\n"))}{new string('\t', depth)}</{field.Name}>"
        : field.Fields.Count > 0 ? $"<{field.Name}>{string.Concat(field.Fields.Select(item => WriteField(item, depth)))}</{field.Name}>"
        : field.Text.Length > 0 ? $"<{field.Name}>{XdbText.Encode(EffectWriter.Escape(field.Text))}</{field.Name}>"
        : $"<{field.Name}/>";

    /// <summary>Mody, z których są pliki wskazane przez obiekt.</summary>
    private IEnumerable<string> FindSources()
    {
        return design.Current.Fields.SelectMany(FindLinks).Where(file => file.Winner.Source.Kind == ResourceSourceKind.Extra && !_files.ContainsKey(file.Path))
            .Select(file => file.Winner.Source.Name);

        static IEnumerable<ResourceFile> FindLinks(ResourceField field) =>
            [.. field.Link?.File is { } file ? (ResourceFile[])[file] : [], .. field.Fields.Concat(field.Object?.Fields ?? []).SelectMany(FindLinks)];
    }
}
