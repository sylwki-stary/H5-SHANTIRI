using Shantiri.Assets.Content;
using Shantiri.Assets.Database;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>Zmiana w zapisie jednej animacji.</summary>
/// <param name="Edit">Dostaje plik i miejsce obiektu BasicSkelAnim.</param>
internal sealed record ClipChange(string Name, Action<XdbText, XmlNode> Edit);

/// <summary>
/// Składa pliki moda dla obiektu z nowymi efektami. Obiekt zostaje pod swoją ścieżką, bo pod nią szuka go gra. Wszystko po drodze do zmienionej
/// animacji (zestaw, animacja, efekt) dostaje kopię pod nową ścieżką, więc inne obiekty, które używają tych samych plików, się nie zmieniają.
/// </summary>
internal sealed class ObjectCopier
{
    private const string CopyFolder = "Shantiri/";

    private readonly ResourceLibrary _library;
    private readonly IReadOnlyDictionary<string, ClipChange> _changes;
    private readonly (string Set, IReadOnlyList<(string Name, string Item)> Items)? _added;
    private readonly IReadOnlySet<string> _old = new HashSet<string>();
    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ResourceSource> _sources = [];
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

    // Dla jednego obiektu: folder jego kopii i nowe ścieżki sprawdzonych plików. Null oznacza plik, który się nie zmienia.
    private string _folder = "";
    private Dictionary<string, string?> _copies = [];

    public ObjectCopier(ResourceLibrary library, IReadOnlyList<ClipEffect> effects)
    {
        _library = library;
        _changes = effects.ToDictionary(effect => effect.Clip.Key, effect => new ClipChange(effect.Clip.Name, (text, node) => SetEffect(text, node, effect)), StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="changes">Zmiany według klucza animacji.</param>
    /// <param name="old">Pliki z poprzedniego zapisu tego samego obiektu. Nowe mogą zająć ich miejsce.</param>
    /// <param name="added">Klucz zestawu animacji i elementy listy, które mają do niego dojść.</param>
    public ObjectCopier(ResourceLibrary library, IReadOnlyDictionary<string, ClipChange> changes, IReadOnlySet<string> old, (string Set, IReadOnlyList<(string Name, string Item)> Items)? added = null) =>
        (_library, _changes, _old, _added) = (library, changes, old, added);

    /// <summary>Gotowe pliki według ścieżki w grze.</summary>
    public IReadOnlyDictionary<string, byte[]> Files => _files;

    /// <summary>Skąd pochodzą zmieniane pliki.</summary>
    public IReadOnlyCollection<ResourceSource> Sources => _sources;

    public static bool IsCopy(string path) => path.StartsWith(CopyFolder, StringComparison.OrdinalIgnoreCase);

    /// <exception cref="InvalidDataException">Do którejś animacji nie prowadzi żadna droga od obiektu.</exception>
    public void Copy(ResourceFile file)
    {
        if (_changes.Count == 0 && _added is null)
            throw new InvalidDataException("Nie ma zmian do zapisania.");
        CopyRoot(file);
        // Model bez własnych animacji bierze je od postaci, więc zmieniają się te postacie.
        if (_done.Count == 0)
            foreach (var owner in new AnimationReader(_library).FindOwners(file).Select(owner => owner.File).Where(owner => owner.ObjectType != "Effect").Distinct())
                CopyRoot(owner);
        string[] missing = [.. _changes.Where(change => !_done.Contains(change.Key)).Select(change => change.Value.Name)];
        if (_added is { } added && !_done.Contains(added.Set))
            missing = [.. missing, "nowy ruch"];
        if (missing.Length > 0)
            throw new InvalidDataException($"Nie znaleziono w plikach obiektu drogi do animacji: {string.Join("; ", missing)}.");
    }

    private void CopyRoot(ResourceFile file)
    {
        _folder = CopyFolder + (file.Path.EndsWith(".xdb", StringComparison.OrdinalIgnoreCase) ? file.Path[..^4] : file.Path);
        _copies = new(StringComparer.OrdinalIgnoreCase) { [file.Path] = null };
        var text = Open(file);
        Visit(text, text.Root, "#");
        if (!text.IsChanged)
            return;
        _files[file.Path] = text.Write(keepsFolder: true);
        _sources.Add(file.Winner.Source);
    }

    /// <summary>Szuka zmienionych animacji tymi samymi drogami, którymi znajduje je <see cref="AnimationReader"/>.</summary>
    /// <param name="key">Klucz animacji, gdyby ten obiekt nią był.</param>
    private void Visit(XdbText text, XmlNode node, string key)
    {
        if (node.Name == "BasicSkelAnim" && _changes.TryGetValue(key, out var change))
        {
            _done.Add(key);
            change.Edit(text, node);
            return;
        }
        if (node.Name == "AnimSet" && _added is { } added && added.Set.Equals(key, StringComparison.OrdinalIgnoreCase))
        {
            _done.Add(key);
            new ObjectText(text, node).AddAnimations(added.Items);
        }
        foreach (var field in node.Children)
            if (field.Name is "ArenaAnimSet" or "AdvMapAnimSet" or "AnimSet" or "SkelAnim" or "Skeleton" or "Model"
                or "Visual" or "AnimCharacter" or "MonsterShared" or "HeroCharacterAdventure" or "Exterior")
                Follow(text, field);
            else if (field.Name == "States")
                foreach (var state in field.Children)
                    Visit(text, state, "");
            else if (field.Name is "animations" or "Animations")
                foreach (var item in field.Children)
                    if ((field.Name == "Animations" ? item : item.Children.FirstOrDefault(part => part.Name == "Anim")) is { } link)
                        Follow(text, link);
    }

    private void Follow(XdbText text, XmlNode field)
    {
        if (string.IsNullOrEmpty(field.Href))
            return;
        if (ObjectReader.GetInlineType(field) is { } type)
        {
            if (field.Children.FirstOrDefault(child => child.Name == type) is { } inline)
                Visit(text, inline, $"#{field.Id}");
            return;
        }
        var (path, id, fragment) = text.Split(field.Href);
        // Obiekt z wnętrza pliku Visit odwiedza tam, gdzie jest zapisany.
        if (id is null && _library.GetFile(path) is { Extension: ".xdb" } file && CopyFile(file) is { } copy)
            text.SetHref(field, $"/{copy}{fragment}");
    }

    /// <returns>Ścieżka kopii albo null, gdy w pliku nic się nie zmienia.</returns>
    private string? CopyFile(ResourceFile file)
    {
        if (_copies.TryGetValue(file.Path, out var known))
            return known;
        _copies[file.Path] = null; // Pliki mogą wskazywać się w kółko.
        XdbText text;
        try
        {
            text = Open(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null; // Jeśli prowadziła tędy droga do animacji, Copy zgłosi jej brak.
        }
        Visit(text, text.Root, $"{file.Path}#");
        if (!text.IsChanged)
            return null;
        var copy = IsOwn(file.Path) ? file.Path : FindFreePath(file.Name);
        _copies[file.Path] = copy;
        _files[copy] = text.Write(keepsFolder: copy == file.Path);
        _sources.Add(file.Winner.Source);
        return copy;
    }

    private void SetEffect(XdbText text, XmlNode clip, ClipEffect effect)
    {
        var old = clip.Children.FirstOrDefault(child => child.Name == "Effect");
        if (effect.Parts.Count == 0)
        {
            text.SetChild(clip, old, "<Effect/>");
            return;
        }
        var field = _library.ReadObject(effect.Clip.Field)?.Find("Effect");
        // Efekt z wcześniejszego zapisu należy już tylko do tej animacji.
        var path = field?.Link is { ObjectId: null } link && IsOwn(link.Path) ? link.Path : FindFreePath($"{FindName(effect.Clip)}.(Effect).xdb");
        _files[path] = new EffectWriter(_library).Write(effect.Parts, ReadOldEffect(field));
        text.SetChild(clip, old, $"<Effect href=\"/{XdbText.Encode(path)}#xpointer(/Effect)\"/>");
    }

    private ResourceObject? ReadOldEffect(ResourceField? field)
    {
        try
        {
            return _library.ReadObject(field);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null; // Zepsuty efekt i tak zastępuje nowy.
        }
    }

    private static string FindName(ModelAnimation clip) => clip.Field.Link?.File?.ShortName
        ?? new string([.. clip.Name.Split(',')[0].Where(c => char.IsAsciiLetterOrDigit(c) || c == '_')]);

    private bool IsOwn(string path) => path.StartsWith(_folder + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Arena i mapa przygody mają często animacje o tej samej nazwie, więc nazwa może dostać numer.</summary>
    private string FindFreePath(string name)
    {
        var end = name.IndexOf('.') is > 0 and var dot ? dot : name.Length;
        for (var number = 1; ; number++)
        {
            var path = $"{_folder}/{name[..end]}{(number == 1 ? "" : $"_{number}")}{name[end..]}";
            if ((_library.GetFile(path) is null || _old.Contains(path)) && !_files.ContainsKey(path))
                return path;
        }
    }

    private XdbText Open(ResourceFile file) => new(file, _library.Read(file, bytes => bytes));
}
