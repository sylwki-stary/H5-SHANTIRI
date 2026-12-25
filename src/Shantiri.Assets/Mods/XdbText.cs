using System.Text;
using Shantiri.Assets.Database;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>
/// Tekst pliku XDB, w którym zmieniają się tylko wskazane miejsca. Reszta zostaje co do bajtu, także pola, których program nie zna.
/// </summary>
internal sealed class XdbText
{
    // Jeden znak to jeden bajt, więc miejsca w tekście są też miejscami w pliku.
    private static readonly Encoding Bytes = Encoding.Latin1;

    private readonly ResourceFile _file;
    private readonly string _text;
    private readonly SortedDictionary<int, (int End, string Text)> _changes = [];

    public XdbText(ResourceFile file, byte[] content)
    {
        (_file, _text) = (file, Bytes.GetString(content));
        Root = XmlNode.Parse(_text);
    }

    public ResourceFile File => _file;
    public XmlNode Root { get; }
    public bool IsChanged => _changes.Count > 0;

    /// <summary>Tekst, który po zapisaniu bajt po bajcie da UTF-8.</summary>
    public static string Encode(string text) => Bytes.GetString(Encoding.UTF8.GetBytes(text));

    public (string Path, string? Id, string Fragment) Split(string href) => ObjectReader.SplitLink(Encoding.UTF8.GetString(Bytes.GetBytes(href)), _file);

    // Gra nie zamienia encji w odwołaniach. H5-Render: docs/pseudocode/xdb.md, ParseAttributes, VA 00B83AE0.
    public void SetHref(XmlNode node, string href) => _changes[node.HrefStart] = (node.HrefStart + node.Href!.Length, Encode(href));

    /// <param name="old">Element do zastąpienia albo null, gdy obiekt go nie ma.</param>
    /// <param name="element">Nowy element, już po <see cref="Encode"/>.</param>
    public void SetChild(XmlNode node, XmlNode? old, string element)
    {
        if (old is not null)
            _changes[old.Span.Start] = (old.Span.End, element);
        else if (node.CloseStart >= 0)
            _changes[node.CloseStart] = (node.CloseStart, _changes.TryGetValue(node.CloseStart, out var known) ? known.Text + element : element);
        else if (node.Span.End - 2 is var end && end > node.Span.Start && _text[end] == '/')
            _changes[end] = _changes.TryGetValue(end, out var added) // Obiekt zapisany jednym znacznikiem trzeba otworzyć.
                ? (node.Span.End, added.Text.Insert(added.Text.Length - node.Name.Length - 3, element)) : (node.Span.End, $">{element}</{node.Name}>");
        else
            throw new InvalidDataException($"Obiekt {node.Name} w pliku {_file.Name} jest ucięty.");
    }

    /// <summary>Element w takiej postaci, w jakiej jest w pliku.</summary>
    public string Copy(XmlNode node) => _text[node.Span.Start..node.Span.End];

    /// <param name="keepsFolder">Plik zostaje w swoim folderze. W innym odwołania względne trzeba zapisać od korzenia gry.</param>
    public byte[] Write(bool keepsFolder)
    {
        if (!keepsFolder && _file.Folder.Length > 0)
            MakeLinksAbsolute(Root);
        var result = new StringBuilder();
        var at = 0;
        foreach (var (start, (end, text)) in _changes)
        {
            result.Append(_text, at, start - at).Append(text);
            at = end;
        }
        return Bytes.GetBytes(result.Append(_text, at, _text.Length - at).ToString());
    }

    private void MakeLinksAbsolute(XmlNode node)
    {
        if (node.Span.End > node.Span.Start && _changes.ContainsKey(node.Span.Start))
            return; // Cały element jest zastąpiony.
        if (node.Href is { Length: > 0 } href && href[0] is not ('#' or '/' or '\\'))
            _changes.TryAdd(node.HrefStart, (node.HrefStart, Encode($"/{_file.Folder}/")));
        foreach (var child in node.Children)
            MakeLinksAbsolute(child);
    }
}
