using System.Collections.Concurrent;
using Shantiri.Assets.Content;
using Shantiri.Assets.Maps;
using Shantiri.Assets.Database;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Files;

internal sealed class ResourceLibrary : IResourceLibrary
{
    private readonly ResourceFile[] _files;
    private readonly Dictionary<string, ResourceFile> _byPath;
    private readonly LinkIndex? _links;
    private readonly ConcurrentDictionary<string, string> _texts;
    private readonly Dictionary<string, string[]> _allFolders;
    private readonly Dictionary<ResourceSource, Dictionary<string, string[]>> _foldersBySource;
    private Action<ResourceFile>? _opened;

    public ResourceLibrary(IReadOnlyList<ResourceSource> sources, IReadOnlyList<string> problems, IEnumerable<ResourceFile> files)
    {
        Sources = sources;
        Problems = problems;
        _texts = new(StringComparer.OrdinalIgnoreCase);
        _files = [.. files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
        _allFolders = IndexFolders(_files.Select(file => file.Folder));
        _foldersBySource = _files
            .SelectMany(file => file.Versions.Select(version => (version.Source, file.Folder)))
            .GroupBy(entry => entry.Source, entry => entry.Folder)
            .ToDictionary(group => group.Key, IndexFolders);
        _byPath = IndexPaths(_files);
    }

    /// <summary>Te same pliki i foldery, uzupełnione o typy i powiązania.</summary>
    private ResourceLibrary(ResourceLibrary other, LinkIndex links)
    {
        (Sources, Problems, _allFolders, _foldersBySource, _texts) = (other.Sources, other.Problems, other._allFolders, other._foldersBySource, other._texts);
        _links = links;
        _files = [.. other._files.Select(file => links.GetObjectType(file) is { } type
            ? file with { ObjectType = type, Kind = ResourceKinds.FromType(type) }
            : file)];
        _byPath = IndexPaths(_files);
    }

    /// <summary>Te same pliki i foldery, z wersjami wybranymi do podglądu.</summary>
    private ResourceLibrary(ResourceLibrary other, IReadOnlyDictionary<string, ResourceVersion> versions)
    {
        (Sources, Problems, _allFolders, _foldersBySource, _texts, _links) =
            (other.Sources, other.Problems, other._allFolders, other._foldersBySource, other._texts, other._links);
        _files = [.. other._files.Select(file => versions.TryGetValue(file.Path, out var version) ? file with { Chosen = FindVersion(file, version) }
            : file.Chosen is null ? file : file with { Chosen = null })];
        _byPath = IndexPaths(_files);
    }

    /// <summary>Te same pliki, a na wierzchu nowe, których nie ma jeszcze na dysku.</summary>
    private ResourceLibrary(ResourceLibrary other, IReadOnlyDictionary<string, byte[]> added)
    {
        (Sources, Problems, _links, _foldersBySource) = (other.Sources, other.Problems, other._links, other._foldersBySource);
        _texts = new(StringComparer.OrdinalIgnoreCase);
        var source = new ResourceSource("Zmiany z edytora", "", ResourceSourceKind.Extra);
        _byPath = new(other._byPath, StringComparer.OrdinalIgnoreCase);
        var fresh = new List<ResourceFile>();
        foreach (var (path, content) in added)
        {
            var version = new ResourceVersion(source, uint.MaxValue, content.Length) { Content = content };
            if (_byPath.TryGetValue(path, out var old))
                _byPath[path] = old with { Versions = [version, .. old.Versions], Chosen = null };
            else
                fresh.Add(_byPath[path] = CreateFile(path, version, content));
        }
        // Projektant woła to po każdej zmianie, więc duży spis zostaje posortowany, a nowe pliki wchodzą na swoje miejsca.
        _files = [.. other._files];
        for (var i = 0; i < _files.Length; i++)
            if (added.ContainsKey(_files[i].Path))
                _files[i] = _byPath[_files[i].Path];
        _allFolders = other._allFolders;
        if (fresh.Count == 0)
            return;
        _files = [.. _files.Concat(fresh).OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)];
        _allFolders = IndexFolders(_files.Select(file => file.Folder));
    }

    private ResourceFile CreateFile(string path, ResourceVersion version, byte[] content)
    {
        var file = new ResourceFile(path, ResourceKinds.FromPath(path), [version]);
        // Typ zna dopiero spis z powiązaniami, tak jak przy plikach z gry.
        return !HasLinks || file.Extension != ".xdb" || SceneReader.TryRead(() => Parse(content, bytes => new XdbText(file, bytes).Root.Name)) is not { Length: > 0 } type
            ? file : file with { ObjectType = type, Kind = ResourceKinds.FromType(type) };
    }

    public static ResourceLibrary Empty { get; } = new([], [], []);

    public IReadOnlyList<ResourceSource> Sources { get; }
    public IReadOnlyList<ResourceFile> Files => _files;
    public IReadOnlyList<string> Problems { get; }
    public bool HasLinks => _links is not null;

    /// <summary>Katalog data na dysku. Zawsze jest w nim co najmniej jedno archiwum.</summary>
    public string? DataFolder => Sources.FirstOrDefault(source => source.Kind == ResourceSourceKind.Archive) is { } archive ? Path.GetDirectoryName(archive.Path) : null;

    public IReadOnlyList<string> GetFolders(ResourceSource? source, string folder)
    {
        var index = source is null ? _allFolders : _foldersBySource.GetValueOrDefault(source);
        return index?.GetValueOrDefault(folder) ?? [];
    }

    public ResourceResult Find(ResourceQuery query, CancellationToken cancellation = default)
    {
        var files = new List<ResourceFile>();
        var kinds = new Dictionary<ResourceKind, int>();
        var types = new Dictionary<string, int>();
        var extensions = new Dictionary<string, int>();
        var winners = new Dictionary<ResourceSource, int>();
        var sizes = new Dictionary<ResourceSize, int>();
        var words = query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searched = 0;
        if (query.InTexts && words.Length > 0)
            ReadTexts(cancellation);

        foreach (var file in _files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (query.Source is { } source && !file.Versions.Any(version => version.Source == source))
                continue;
            if (!query.WholeSource && !IsInside(file.Folder, query.Folder))
                continue;
            searched++;
            if (query.ManyVersions && file.Versions.Count < 2)
                continue;
            if (query.MissingLinks && GetMissing(file).Count == 0)
                continue;
            if (!words.All(word => file.Path.Contains(word, StringComparison.OrdinalIgnoreCase)
                || query.InTexts && _texts.TryGetValue(file.Path, out var text) && text.Contains(word, StringComparison.CurrentCultureIgnoreCase)))
                continue;

            var size = ResourceQuery.SizeOf(file.Winner.Size);
            var kindFits = query.Kind is null || query.Kind == file.Kind;
            var typeFits = query.ObjectType is null || query.ObjectType == file.ObjectType;
            var extensionFits = query.Extension is null || query.Extension == file.Extension;
            var winnerFits = query.Winner is null || query.Winner == file.Winner.Source;
            var sizeFits = query.Size is null || query.Size == size;

            // Przy każdym filtrze liczymy pliki, które przeszły pozostałe. Dzięki temu widać, co da jego zmiana.
            var fits = new[] { kindFits, typeFits, extensionFits, winnerFits, sizeFits }.Count(fit => fit);
            bool OthersFit(bool fit) => fits - (fit ? 1 : 0) == 4;
            if (OthersFit(kindFits))
                Count(kinds, file.Kind);
            if (OthersFit(typeFits) && file.ObjectType is not null)
                Count(types, file.ObjectType);
            if (OthersFit(extensionFits))
                Count(extensions, file.Extension);
            if (OthersFit(winnerFits))
                Count(winners, file.Winner.Source);
            if (OthersFit(sizeFits))
                Count(sizes, size);

            if (fits == 5 && (query.IsSearch || file.Folder.Equals(query.Folder, StringComparison.OrdinalIgnoreCase)))
                files.Add(file);
        }

        var folders = query.IsSearch ? [] : GetFolders(query.Source, query.Folder);
        return new(folders, Sort(files, query), searched, kinds, types, extensions, winners, sizes);
    }

    /// <summary>Czyta teksty i skrypty, których treści jeszcze nie zna. Zostają w pamięci, bo następne szukanie też ich potrzebuje.</summary>
    private void ReadTexts(CancellationToken cancellation) =>
        Parallel.ForEach(_files.Where(file => file.Extension is ".txt" or ".lua" && !_texts.ContainsKey(file.Path)), new() { CancellationToken = cancellation }, file =>
            _texts[file.Path] = SceneReader.TryRead(() => Read(file, file.Winner, TextDecoder.Read).Text) ?? "");

    public Stream Open(ResourceFile file, ResourceVersion version)
    {
        _opened?.Invoke(file);
        return version.Content is { } content ? new MemoryStream(content, writable: false)
            : version.Source.Kind == ResourceSourceKind.LooseFiles ? File.OpenRead(Path.Combine(version.Source.Path, file.Path))
            : ZipArchiveReader.Open(version.Source.Path, version.Position);
    }

    /// <summary>Ten sam spis, w którym te pliki wygrywają z wersjami z gry. Zawartość zostaje w pamięci.</summary>
    public ResourceLibrary WithFiles(IReadOnlyDictionary<string, byte[]> files) => new(this, files);

    IResourceLibrary IResourceLibrary.WithFiles(IReadOnlyDictionary<string, byte[]> files) => WithFiles(files);

    public IReadOnlyList<FileLink> ReadLinks(ResourceFile file) =>
        OpenText(file) is { Root.Name.Length: > 0 } text ? new FileLinks(text, GetFile).Read() : throw new InvalidDataException("Ten plik XDB jest pusty.");

    public byte[] ReplaceLink(ResourceFile file, string place, ResourceFile? target, string type) => new FileLinks(OpenText(file), GetFile).Replace(place, target, type);

    public ImportedFile ImportFile(string path, string type, ResourceFile? old, Func<byte[], TextureImage>? decode, float scale) => new FileImporter(this).Import(path, type, old, decode, scale);

    public ImportedFile CreateAnimationSet(ResourceFile clip, IReadOnlyList<string> names) => new FileImporter(this).CreateAnimationSet(clip, names);

    private XdbText OpenText(ResourceFile file) => new(file, Read(file, bytes => bytes));

    /// <summary>Ten sam spis, który zgłasza każdy otwarty plik.</summary>
    public ResourceLibrary WithObserver(Action<ResourceFile> opened)
    {
        var result = (ResourceLibrary)MemberwiseClone();
        result._opened = opened;
        return result;
    }

    public ResourceFile? GetFile(string path) => _byPath.GetValueOrDefault(path);

    public ResourceObject ReadObject(ResourceFile file, string? id = null)
    {
        using var stream = Open(file, file.Shown);
        return new ObjectReader(GetFile).Read(file, stream, id);
    }

    public ResourceObject? ReadObject(ResourceField? field) => field?.Object
        ?? (field?.Link is { IsMissing: false, File: { Extension: ".xdb" } file } link ? ReadObject(file, link.ObjectId) : null);

    public ModelContent? ReadModel(ResourceFile file, ResourceObject source, bool underground = false)
    {
        if (EffectReader.HasStage(source))
            return new EffectReader(this).ReadStage(source, file.Name);
        if (SceneReader.IsScene(source))
            return new SceneReader(this).Read(source, file);
        if (MapReader.IsMap(source))
            return new MapReader(this).Read(source, file.Name, underground);
        if (ObjectLook.Find(this, source) is { } look)
            return look.IsOnlyEffect(this) && ReadObject(look.Effect) is { } effect ? new EffectReader(this).ReadStage(effect, file.Name)
                : ReadObject(look.Model) is { } found ? new ModelReader(this).Read(SceneReader.FileOf(look.Model), found) : null;
        if (source.Type is not ("AnimSet" or "BasicSkelAnim"))
            return new ModelReader(this).Read(file.Name, source);
        foreach (var (user, owner) in new AnimationReader(this).FindAllOwners(file))
            if (new ModelReader(this).Read(user.Name, owner) is { } model)
                return model;
        return null;
    }

    public IReadOnlyList<ObjectVariant> FindVariants(ResourceObject source) => LookVariants.Find(this, source);

    public IReadOnlyList<ModelAnimation> FindAnimations(ResourceFile file, ResourceObject source) => new AnimationReader(this).Find(file, source);

    public AnimationContent ReadAnimation(ModelAnimation animation, IReadOnlyList<EffectPart>? parts) => new AnimationReader(this).Read(animation, parts);

    public EffectBlocks? ReadEffect(ResourceObject source, string name) => new EffectReader(this).ReadBlocks(source, name);

    public SceneLight ReadLight(ResourceFile file) => LightReader.Read(this, file.Name, ReadObject(file));

    public ModSummary SaveMod(string path, ResourceFile file, IReadOnlyList<ClipEffect> effects)
    {
        var copier = new ObjectCopier(this, effects);
        copier.Copy(file);
        ModArchive.Save(path, copier.Files, this);
        string[] files = [.. copier.Files.Keys.Order(StringComparer.OrdinalIgnoreCase)];
        return new([.. files.Where(name => !ObjectCopier.IsCopy(name))], [.. files.Where(ObjectCopier.IsCopy)],
            [.. copier.Sources.Where(source => source.Kind == ResourceSourceKind.Extra && !source.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
                .Select(source => source.Name).Distinct()]);
    }

    public ResourceVersion? FindOriginal(ResourceFile file)
    {
        var mods = GetFile(ModArchive.Marker)?.Versions.Select(version => version.Source).ToArray() ?? [];
        return mods.Contains(file.Winner.Source) ? file.Versions.FirstOrDefault(version => !mods.Contains(version.Source)) : null;
    }

    public MapObjectFiles CreateMapObject(MapObjectDesign design) => new MapObjectWriter(this, design).Write();

    public MapObjectFiles SaveMapObject(string path, MapObjectDesign design)
    {
        var result = CreateMapObject(design);
        var archive = new ModArchive(path);
        foreach (var (name, content) in result.Files)
            // Plik taki sam jak w grze nie jest zmianą, więc mod ma go nie mieć. Tak wraca oryginał.
            if (GetFile(name)?.Versions.FirstOrDefault(version => !version.Source.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } original
                && Read(GetFile(name)!, original, bytes => bytes).AsSpan().SequenceEqual(content))
                archive.Remove(name);
            else
                archive.Set(name, content);
        archive.Write(this);
        return result with { NeededMods = [.. result.NeededMods.Where(name => !name.Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))] };
    }

    public void SaveCopy(ResourceFile file, ResourceVersion version, string path) => ResourceExporter.SaveFile(this, file, version, path, FileMode.Create);

    public CopySummary SaveCopies(ResourceSource? source, string folder, string target, IProgress<int>? progress, CancellationToken cancellation) =>
        ResourceExporter.SaveFolder(this,
            [
                .. from file in _files
                   where IsInside(file.Folder, folder)
                   let version = source is null ? file.Winner : file.Versions.FirstOrDefault(version => version.Source == source)
                   where version is not null
                   select (file, version),
            ], folder, target, progress, cancellation);

    public ResourceContent? ReadContent(ResourceFile file, int textureSize)
    {
        Func<byte[], ResourceContent>? read = file.Extension == ".dds" ? bytes => DdsReader.Read(bytes, textureSize)
            : file.Extension == ".txt" ? TextDecoder.ReadGameText : file.Extension is ".lua" or ".xdb" ? TextDecoder.Read
            : SoundReader.IsSoundFile(file) ? SoundReader.Read
            : IsInside(file.Folder, "bin/Geometries") ? GeometryReader.Read
            : IsInside(file.Folder, "bin/Skeletons") ? GrannyReader.ReadSkeleton
            : IsInside(file.Folder, "bin/Animations") ? GrannyReader.ReadClip
            : null;
        return read is null ? null : Read(file, read);
    }

    /// <summary>Wczytuje cały plik i oddaje go czytnikowi. Każdy błąd w danych kończy się tym samym wyjątkiem.</summary>
    public T Read<T>(ResourceFile file, Func<byte[], T> read) => Read(file, file.Shown, read);

    public T Read<T>(ResourceFile file, ResourceVersion version, Func<byte[], T> read)
    {
        using var stream = Open(file, version);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return Parse(bytes, read);
    }

    public static T Parse<T>(byte[] bytes, Func<byte[], T> read)
    {
        try
        {
            return read(bytes);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Plik jest ucięty albo uszkodzony.", e);
        }
    }

    public GameSound? ReadSound(ResourceFile file, ResourceObject? source) => new SoundReader(this).Read(file, source);

    public SceneSounds ReadSceneSounds(SceneContent scene) => new SceneSoundReader(this).Read(scene);

    public SceneObjectFacts ReadSceneObject(SceneObject source) => new SceneObjectReader(this).Read(source);

    public ResourceFile? FindTexture(ResourceObject source)
    {
        // Materiał wskazuje teksturę, a ona plik DDS. Granica chroni przed odwołaniami w kółko.
        for (var step = 0; step < 4; step++)
        {
            if (source.ContentFile is { Extension: ".dds" } found)
                return found;
            if (ReadObject(source.Find("Texture")) is not { } texture)
                return null;
            source = texture;
        }
        return null;
    }

    public IResourceLibrary WithLinks(CancellationToken cancellation) => new ResourceLibrary(this, LinkIndex.Create(this, cancellation));

    public IResourceLibrary WithVersions(IReadOnlyDictionary<string, ResourceVersion> versions) => new ResourceLibrary(this, versions);

    // Po odświeżeniu gry plik w tym samym źródle może mieć inną datę albo położenie.
    private static ResourceVersion? FindVersion(ResourceFile file, ResourceVersion wanted) =>
        (file.Versions.FirstOrDefault(version => version == wanted) ?? file.Versions.FirstOrDefault(version => version.Source == wanted.Source)) is { } found
            && found != file.Winner ? found : null;

    public IReadOnlyList<ResourceFile> GetUsers(ResourceFile file) =>
        _links is null ? [] : [.. _links.GetUsers(file).Select(path => _byPath[path])];

    public IReadOnlyList<string> GetMissing(ResourceFile file) => _links?.GetMissing(file) ?? [];

    private static Dictionary<string, ResourceFile> IndexPaths(ResourceFile[] files) =>
        files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);

    private static bool IsInside(string folder, string parent) =>
        parent.Length == 0
        || (folder.StartsWith(parent, StringComparison.OrdinalIgnoreCase) && (folder.Length == parent.Length || folder[parent.Length] == '/'));

    private static void Count<T>(Dictionary<T, int> counts, T value) where T : notnull =>
        counts[value] = counts.GetValueOrDefault(value) + 1;

    private static IReadOnlyList<ResourceFile> Sort(List<ResourceFile> files, ResourceQuery query)
    {
        IOrderedEnumerable<ResourceFile> By<T>(Func<ResourceFile, T> key, IComparer<T>? comparer = null) =>
            query.Descending ? files.OrderByDescending(key, comparer) : files.OrderBy(key, comparer);

        var sorted = query.Order switch
        {
            ResourceOrder.Kind => By(file => file.Kind),
            ResourceOrder.Source => By(file => file.Winner.Source.Name, StringComparer.OrdinalIgnoreCase),
            ResourceOrder.Versions => By(file => file.Versions.Count),
            ResourceOrder.Size => By(file => file.Winner.Size),
            _ => By(file => file.Name, StringComparer.OrdinalIgnoreCase),
        };
        return query.Order == ResourceOrder.Name ? [.. sorted] : [.. sorted.ThenBy(file => file.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Dla każdego folderu zbiera nazwy jego podfolderów, także tych, w których nie ma bezpośrednio plików.</summary>
    private static Dictionary<string, string[]> IndexFolders(IEnumerable<string> folders)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in folders)
            for (var folder = start; folder.Length > 0 && known.Add(folder);)
            {
                var slash = folder.LastIndexOf('/');
                var parent = slash < 0 ? "" : folder[..slash];
                if (!children.TryGetValue(parent, out var names))
                    children.Add(parent, names = []);
                names.Add(folder[(slash + 1)..]);
                folder = parent;
            }
        return children.ToDictionary(
            entry => entry.Key, entry => entry.Value.Order(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparer.OrdinalIgnoreCase);
    }
}
