using System.Globalization;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Database;

/// <summary>Zamienia plik XDB na obiekt z polami i rozwiązuje jego odwołania.</summary>
/// <param name="findFile">Szuka pliku gry po ścieżce, bez względu na wielkość liter.</param>
internal sealed class ObjectReader(Func<string, ResourceFile?> findFile)
{
    /// <exception cref="InvalidDataException">Plik nie zawiera takiego obiektu.</exception>
    public ResourceObject Read(ResourceFile file, Stream content, string? id = null)
    {
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        var root = XmlNode.Parse(reader.ReadToEnd());
        // H5-Render: docs/pseudocode/xdb.md, ReadDocument, VA 00C748A0: bez nazwy korzenia nie ma obiektu.
        if (root.Name.Length == 0)
            throw new InvalidDataException("Ten plik XDB jest pusty. Gra także nie znajdzie w nim obiektu.");

        var document = new Document(file, root, findFile);
        if (id is null)
            return document.CreateObject(root, null);
        return document.FindInline(id) is { } node && document.CreateField(node, "").Object is { } inline
            ? inline
            : throw new InvalidDataException($"W pliku nie ma obiektu o identyfikatorze {id}.");
    }

    /// <summary>Dzieli odwołanie na ścieżkę od korzenia gry, identyfikator obiektu i część od znaku #.</summary>
    /// <returns>Pusta ścieżka oznacza ten sam plik.</returns>
    // H5-Render: docs/pseudocode/xdb.md, VA 00B9D3A0, 00B9EA00 i 009EB500. Człon ".." nie jest skracany.
    // Z dwóch ukośników na początku jeden zdejmuje złożenie ścieżki, a drugi otwarcie pliku. Trzeci już zostaje. docs/engine/03-database.md §1, VA 009DF2E0
    public static (string Path, string? Id, string Fragment) SplitLink(string href, ResourceFile file)
    {
        var hash = href.LastIndexOf('#');
        var (path, fragment) = hash < 0 ? (href, "") : (href[..hash], href[hash..]);
        path = path.Replace('\\', '/');
        if (path.Length > 0)
            path = path[0] == '/' ? path[(path.StartsWith("//", StringComparison.Ordinal) && !path.StartsWith("///", StringComparison.Ordinal) ? 2 : 1)..] : file.Folder.Length == 0 ? path : $"{file.Folder}/{path}";
        return (path, Between(fragment, "id(", ")"), fragment);
    }

    /// <summary>Typ obiektu zapisanego w tym elemencie albo null, gdy element nie zawiera obiektu.</summary>
    public static string? GetInlineType(XmlNode node) =>
        node.Href is { } href && href.StartsWith("#n:", StringComparison.Ordinal) ? Between(href, "(", ")") ?? "" : null;

    internal static string? Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0)
            return null;
        from += start.Length;
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? null : text[from..to];
    }

    /// <summary>Katalog w bin z danymi tego obiektu albo pusty tekst, gdy obiekt danych nie ma.</summary>
    // Plik z danymi obiektu. H5-Render: docs/engine/06-geometry.md, 07-animation.md, 12-light.md, 12d-light-helpers.md,
    // 13-effects.md, 15a-image2d-functions.md i docs/pseudocode/sound-code.md.
    internal static string GetBinFolder(XmlNode node) => node.Name switch
    {
        "Geometry" => "Geometries",
        // Bryła z pustym pudełkiem nigdy nie ma pliku. H5-Render: docs/engine/03f-missing-files.md §3
        "AIGeometry" => IsEmptyBox(node.Children.FirstOrDefault(child => child.Name == "AABBHalfSize")) ? "" : "AIGeometries",
        "Skeleton" => "Skeletons",
        "BasicSkelAnim" => "Animations",
        "Particle" => "Effects",
        "AnimLight" => "Lights",
        "ArenaDesc" => "Lightmaps",
        "Font" => "Fonts",
        "Sound" => node.Children.Any(child => child is { Name: "NeedLocalization", Text: "true" or "1" }) ? "SoundsLoc" : "Sounds",
        _ => "",
    };

    private static bool IsEmptyBox(XmlNode? half) => half is { Children.Count: > 0 } && half.Children.All(side =>
        float.TryParse(side.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number == 0);

    /// <summary>
    /// Czy pole ma ścieżkę źródła, z którego twórcy gry przygotowali plik: sceny z programu graficznego albo jej ustawień.
    /// Klasy silnika nie mają takich pól (H5-Render: research/evidence/RN140A-fields.csv), więc brak tego pliku niczego nie psuje.
    /// </summary>
    internal static bool IsSourcePath(string name) => name is "SrcName" or "ExpScene" or "ExpSrcScene" or "ExpSrcClip" or "ExpSrcClipFolder" or "ExpSettingsFile";

    private sealed class Document(ResourceFile file, XmlNode root, Func<string, ResourceFile?> findFile)
    {
        private Dictionary<string, XmlNode>? _inline;

        public ResourceObject CreateObject(XmlNode node, string? id)
        {
            var folder = GetBinFolder(node);
            return new(node.Name, ResourceKinds.FromType(node.Name), id, [.. node.Children.Select(child => CreateField(child, folder))]);
        }

        /// <param name="binFolder">Katalog w bin dla pola uid albo pusty tekst, gdy to pole nie wskazuje pliku.</param>
        public ResourceField CreateField(XmlNode node, string binFolder)
        {
            // H5-Render: docs/pseudocode/xdb.md, VA 00B9CD00 i 00B9D3A0: obiekt w środku jest w elemencie o nazwie swojego typu.
            if (GetInlineType(node) is { } type)
            {
                var content = string.IsNullOrEmpty(node.Id) ? null : node.Children.FirstOrDefault(child => child.Name == type);
                return new(node.Name, "", []) { Object = content is null ? null : CreateObject(content, node.Id) };
            }

            if (!string.IsNullOrEmpty(node.Href))
            {
                if (IsSourcePath(node.Name))
                    return new(node.Name, node.Href, []);
                var link = CreateLink(node.Href);
                return new(node.Name, link.Path, []) { Link = link };
            }

            var text = XmlNode.Decode(node.Text);
            if (node.Name == "uid" && binFolder.Length > 0 && Guid.TryParseExact(text.TrimEnd(), "D", out var uid) && uid != Guid.Empty)
            {
                // H5-Render: docs/pseudocode/xdb.md, VA 00C6F6A0.
                var path = $"bin/{binFolder}/{uid.ToString("D").ToUpperInvariant()}";
                var found = findFile(path);
                // Światło wypalone jest dodatkiem do areny. Gra działa bez niego, więc nie zgłaszamy braku.
                if (found is not null || binFolder != "Lightmaps")
                    return new(node.Name, found?.Path ?? path, []) { Link = new(found?.Path ?? path, found, null, found is null) };
            }
            return new(node.Name, text, [.. node.Children.Select(child => CreateField(child, ""))]);
        }

        /// <summary>Element z obiektem o tym identyfikatorze. Przy powtórzeniu gra bierze pierwszy.</summary>
        public XmlNode? FindInline(string id)
        {
            if (_inline is null)
            {
                _inline = new(StringComparer.OrdinalIgnoreCase);
                Collect(root);
            }
            return _inline.GetValueOrDefault(id);

            void Collect(XmlNode node)
            {
                if (node.Id is { Length: > 0 } found && node.Href?.StartsWith("#n:", StringComparison.Ordinal) == true)
                    _inline.TryAdd(found, node);
                foreach (var child in node.Children)
                    Collect(child);
            }
        }

        private ResourceLink CreateLink(string href)
        {
            var (path, id, fragment) = SplitLink(href, file);
            var isHere = path.Length == 0;
            var found = isHere ? file : findFile(path);
            return new(found?.Path ?? path, found, id, found is null || (isHere && id is not null && FindInline(id) is null)) { Fragment = fragment };
        }
    }
}
