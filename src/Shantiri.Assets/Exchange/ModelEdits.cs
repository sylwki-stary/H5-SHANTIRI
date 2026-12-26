using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Database;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Zbiera zmiany jednego modelu: podmienione pliki, nowe pliki i poprawki w XDB. Pliki z gry zostają pod swoimi ścieżkami, a nowe trafiają do
/// folderu programu. Reszta tekstu XDB nie zmienia się co do bajtu.
/// </summary>
/// <param name="folder">Folder na nowe pliki albo null, gdy wynika ze ścieżki obiektu.</param>
internal sealed class ModelEdits(ResourceLibrary library, ResourceFile root, string? folder = null)
{
    public const string ProgramFolder = "Shantiri/";

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XdbText> _texts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder na nowe pliki tego obiektu.</summary>
    public string Folder { get; } = folder ?? FolderOf(root.Path);

    public static string FolderOf(string path) => ProgramFolder + (path.EndsWith(".xdb", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path);

    /// <summary>Podmienia plik z gry.</summary>
    public void SetFile(ResourceFile file, byte[] content) => _files[file.Path] = content;

    /// <summary>Dokłada nowy plik do folderu obiektu.</summary>
    /// <returns>Ścieżka w grze.</returns>
    public string AddFile(string name, byte[] content)
    {
        var path = $"{Folder}/{Clean(name)}";
        _files.Add(path, content);
        return path;
    }

    /// <summary>Dokłada nowy plik do katalogu bin, w którym nazwami są identyfikatory.</summary>
    /// <param name="folder">Na przykład Skeletons.</param>
    /// <returns>Identyfikator do pola uid.</returns>
    public string AddBinary(string folder, string name, byte[] content)
    {
        var id = CreateId($"{root.Path}|{folder}|{name}");
        _files.Add($"bin/{folder}/{id}", content);
        return id;
    }

    /// <summary>Czy nazwa pliku w folderze obiektu jest już zajęta.</summary>
    public bool IsUsed(string name) => _files.ContainsKey($"{Folder}/{Clean(name)}");

    /// <summary>Identyfikator, który dla tej samej nazwy jest zawsze taki sam. Dzięki temu kolejny zapis zastępuje poprzedni.</summary>
    public static string CreateId(string name) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant()))).ToString("D").ToUpperInvariant();

    /// <summary>Opis nowej animacji, jeszcze bez dźwięku i efektu.</summary>
    /// <param name="root">Kość główna szkieletu.</param>
    // Pola i ich kolejność jak w animacjach z gry.
    public static byte[] CreateClipText(string id, string root) => Encoding.UTF8.GetBytes($"""
        <?xml version="1.0" encoding="UTF-8"?>
        <BasicSkelAnim>
        	<SrcName href=""/>
        	<uid>{id}</uid>
        	<ExpSrcClip href=""/>
        	<ExpRootTransform>{XdbText.Encode(root)}</ExpRootTransform>
        	<ExpFrameFirst>0</ExpFrameFirst>
        	<ExpFrameLast>0</ExpFrameLast>
        	<ExpSettingsFile href=""/>
        	<MovementSpeed>0</MovementSpeed>
        	<SpeedFactor>1</SpeedFactor>
        	<Sound/>
        	<Effect/>
        	<SpeedLineFallTime>250</SpeedLineFallTime>
        	<SpeedLineMaterial/>
        </BasicSkelAnim>

        """.ReplaceLineEndings("\r\n"));

    // Gra porównuje nazwy w stronie kodowej systemu, więc bezpieczne są tylko zwykłe litery. H5-Render: docs/pseudocode/xdb.md, HrefToDBID, VA 00B9D3A0
    public static string Clean(string name)
    {
        var result = new string([.. name.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => c switch { 'ł' => 'l', 'Ł' => 'L', _ => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '(' or ')' ? c : '_' })]);
        return result.Trim('.', '_') is { Length: > 0 } clean ? clean : "bez_nazwy";
    }

    /// <summary>Element z obiektem, do którego prowadzi pole.</summary>
    public ObjectText Find(ResourceField field)
    {
        if (field.Link is { File: { } file, ObjectId: null })
            return new(Open(file), Open(file).Root);
        var id = field.Link?.ObjectId ?? field.Object?.Id;
        // Obiekt zapisany w środku ma identyfikator niepowtarzalny w całej grze, więc wskazuje też swój plik.
        foreach (var candidate in field.Link?.File is { } known ? [known] : library.Files.Where(file => file.Extension == ".xdb"))
            if (FindInline(Open(candidate).Root, id) is { } node)
                return new(Open(candidate), node.Children.First(child => child.Name == ObjectReader.GetInlineType(node)));
        throw new InvalidDataException("Nie znaleziono w plikach modelu obiektu, który trzeba zmienić.");
    }

    public IReadOnlyDictionary<string, byte[]> Write()
    {
        var result = new Dictionary<string, byte[]>(_files, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, text) in _texts)
            if (text.IsChanged)
                result[path] = text.Write(keepsFolder: true);
        return result;
    }

    private XdbText Open(ResourceFile file)
    {
        if (!_texts.TryGetValue(file.Path, out var text))
            _texts.Add(file.Path, text = new(file, library.Read(file, bytes => bytes)));
        return text;
    }

    private static XmlNode? FindInline(XmlNode node, string? id) => node.Id is not null && string.Equals(node.Id, id, StringComparison.OrdinalIgnoreCase)
        && ObjectReader.GetInlineType(node) is { } type && node.Children.Any(child => child.Name == type) ? node
        : node.Children.Select(child => FindInline(child, id)).FirstOrDefault(found => found is not null);
}

/// <summary>Obiekt w pliku XDB, w którym da się zmieniać pojedyncze pola.</summary>
internal readonly record struct ObjectText(XdbText Text, XmlNode Node)
{
    public XmlNode? Find(string name) => Node.Children.FirstOrDefault(child => child.Name == name);

    /// <param name="element">Cały element z polem, już po <see cref="XdbText.Encode"/>.</param>
    public void Set(string name, string element) => Text.SetChild(Node, Find(name), element);

    public void SetValue(string name, string value) => Set(name, $"<{name}>{value}</{name}>");

    public void SetVector(string name, Vector3 value) =>
        SetValue(name, $"<x>{Format(value.X)}</x><y>{Format(value.Y)}</y><z>{Format(value.Z)}</z>");

    public void SetLink(string name, string path, string type) => Set(name, CreateLink(name, path, type));

    /// <summary>Zastępuje całą listę.</summary>
    public void SetItems(string name, IEnumerable<string> items) => SetValue(name, string.Concat(items));

    /// <summary>Dokłada animacje na końcu listy zestawu. Zastępuje wpis o tej samej nazwie, bo gra bierze pierwszy, jaki znajdzie.</summary>
    /// <param name="items">Nazwa, którą zna gra, i element listy.</param>
    // H5-Render: docs/engine/07b-animation-code.md, SAnimSet::Find, VA 00C84B60
    public void AddAnimations(IReadOnlyList<(string Name, string Item)> items)
    {
        const string name = "animations";
        if (Find(name) is not { } list)
            SetItems(name, items.Select(item => item.Item));
        else
            foreach (var (kind, item) in items)
                Text.SetChild(list, list.Children.FirstOrDefault(old => old.Children.Any(part => part.Name == "Kind" && part.Text.Trim() == kind)), item);
    }

    /// <summary>Elementy listy w takiej postaci, w jakiej są w pliku.</summary>
    public string[] CopyItems(string name)
    {
        var text = Text;
        return [.. (Find(name)?.Children ?? []).Select(text.Copy)];
    }

    public static string CreateLink(string name, string path, string type) => $"<{name} href=\"/{XdbText.Encode(path)}#xpointer(/{type})\"/>";

    // Sześć cyfr znaczących, tak jak w plikach gry.
    private static string Format(float value) => value.ToString("G6", CultureInfo.InvariantCulture) is var text && text.Contains('E') ? value.ToString("0.########", CultureInfo.InvariantCulture) : text;
}
