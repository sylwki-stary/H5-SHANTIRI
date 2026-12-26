using System.Security.Cryptography;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Wymiana modeli z edytorami grafiki.</summary>
/// <param name="animator">Liczy ruch kości do pliku .glb i do porównania z tym, co wróciło.</param>
/// <param name="decode">Czyta obrazy inne niż PNG, na przykład JPEG. Bez tego program prosi o PNG.</param>
public sealed class ModelExchange(IAnimator animator, Func<byte[], TextureImage>? decode = null) : IModelExchange
{
    private const string NewObjects = ModelEdits.ProgramFolder + "Modele/";

    public bool CanExchange(IResourceLibrary library, ResourceFile file) =>
        file.Extension == ".xdb" && SceneReader.TryRead(() => ExchangeSource.FindModel((ResourceLibrary)library, file)) is not null;

    public ExportSummary Export(IResourceLibrary library, ResourceFile file, string path)
    {
        var source = ReadGame((ResourceLibrary)library, file, out var files);
        var (scene, problems) = new ModelExporter(source, animator).Export();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // Zapiski na końcu: gdy ich zapis się nie uda, stare i tak nie pasowałyby do nowego pliku.
        var notes = Path.ChangeExtension(path, ExchangeNotes.Extension);
        File.Delete(notes);
        WriteFile(path, GltfWriter.Write(scene));
        WriteFile(notes, ExchangeNotes.Write(file, [.. source.Clips.SelectMany(clip => clip.Links)], files));
        return new(path, source.Parts.Count, scene.Images.Count, scene.Skins.Sum(skin => skin.Joints.Length), scene.Animations.Count, problems);
    }

    public bool IsExportOf(ResourceFile file, string path) =>
        string.Equals(ExchangeNotes.ReadObjectPath(Path.ChangeExtension(path, ExchangeNotes.Extension)), file.Path, StringComparison.OrdinalIgnoreCase);

    public ModelImport Import(IResourceLibrary library, ResourceFile file, string path, IReadOnlyDictionary<string, int> answers)
    {
        var game = (ResourceLibrary)library;
        var scene = GltfReader.Read(ReadFile(path));
        IReadOnlyDictionary<string, byte[]> original;
        var clean = FindOriginal(game);
        // Bez zapisków, na przykład dla modelu z internetu, punktem odniesienia jest oryginał z gry, a nie model zapisany wcześniej w modzie.
        var source = IsExportOf(file, path) ? ExchangeNotes.Read(Path.ChangeExtension(path, ExchangeNotes.Extension), out original) : ReadGame(clean, file, out original);
        return CreateImport(game, clean, file, original, new ModelImporter(source, scene, animator, decode, answers));
    }

    /// <summary>Zmiany z importera jako model, który da się obejrzeć i zapisać.</summary>
    /// <param name="clean">Spis z <see cref="FindOriginal"/>.</param>
    /// <param name="original">Pliki modelu, z którymi importer porównywał scenę. Przy wersji z moda pliki oryginału z gry.</param>
    /// <param name="copied">Pliki wersji z moda, z którą importer porównywał scenę, albo null. Te, których gra nie ma albo ma inne, trafią do moda razem ze zmianami.</param>
    internal static ModelImport CreateImport(ResourceLibrary game, ResourceLibrary clean, ResourceFile file, IReadOnlyDictionary<string, byte[]> original, ModelImporter importer,
        IReadOnlyDictionary<string, byte[]>? copied = null)
    {
        var files = importer.Files;
        if (copied is not null)
        {
            // Pliku, który jest tylko w modzie, spis oryginałów nie ma czym zastąpić. Trzeba go zapisać jeszcze raz, bo nowy zapis zdejmuje z moda poprzedni.
            var saved = FindMods(game).SelectMany(mod => mod.Archive.FindModelFiles().Where(known => known.Before is null && clean.GetFile(known.Name)?.Winner.Source.Path == mod.Path).Select(known => known.Name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var used = FindFiles(clean.WithFiles(copied).WithFiles(importer.Files), file);
            files = copied.Where(known => used.Contains(known.Key) && !importer.Files.ContainsKey(known.Key) && (saved.Contains(known.Key) || !IsSame(clean, known.Key, known.Value))).Concat(importer.Files)
                .ToDictionary(StringComparer.OrdinalIgnoreCase);
        }
        // Mod może już mieć kopie z poprzedniego zapisu, a podgląd ma pokazać to, co jest w pliku teraz.
        var ready = game.WithFiles(original).WithFiles(files);
        return new(ready.GetFile(file.Path) ?? file, ready, importer.Changes, [.. importer.Notes, .. FindConflicts(game, file, original, files.Keys)],
            importer.Questions, FindUsers(game, file, original, files.Keys))
        {
            Game = game, Files = files, OriginalFiles = original, Original = clean,
            IsInGame = files.Count > 0 && files.All(changed => IsSame(game, changed.Key, changed.Value)),
        };
    }

    public ImportSummary Save(ModelImport import, string modPath, ImportTarget target, string name = "")
    {
        if (!import.CanSave)
            throw new InvalidDataException(import.Open > 0 ? "Najpierw popraw to, co pokazują uwagi i pytania." : "Nie ma zmian do zapisania.");
        var game = (ResourceLibrary)import.Game;
        var archive = new ModArchive(modPath);
        var root = import.File.Path;
        var files = import.Files;
        if (target != ImportTarget.Everywhere)
        {
            string? newRoot = null;
            var folder = ModelEdits.FolderOf(root);
            if (target == ImportTarget.NewObject)
            {
                if (name.Trim().Length == 0)
                    throw new InvalidDataException("Podaj nazwę nowego obiektu.");
                name = ModelEdits.Clean(name.Trim());
                folder = NewObjects + name;
                newRoot = $"{folder}/{name}{FindEnding(import.File.Name)}";
                if (game.GetFile(newRoot) is not null && archive.GetModelFiles(newRoot).Count == 0)
                    throw new InvalidDataException($"Obiekt {name} już jest w grze. Podaj inną nazwę.");
            }
            // Pliki z wcześniejszego zapisu, których w grze nie ma, i tak należą tylko do tego obiektu.
            var own = archive.GetModelFiles(root).Where(path => game.GetFile(path) is not { } known || known.Versions.All(version => version.Source.Path.Equals(modPath, StringComparison.OrdinalIgnoreCase)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mover = new ModelMover(import.OriginalFiles, files, root);
            files = mover.Move(folder, newRoot, own);
            if (mover.Unreachable.Count > 0)
                throw new InvalidDataException("Animacje należą do postaci, która używa tego modelu, więc kopia samego modelu by ich nie miała. Otwórz postać i zapisz model z jej widoku albo wybierz zapis dla wszystkich obiektów.");
            root = newRoot ?? root;
        }
        // Pliki z poprzedniego zapisu, których teraz nie ma, znikną z moda, więc wróci to, co było przedtem.
        var removed = archive.GetModelFiles(root).Where(path => !files.ContainsKey(path) && import.OriginalFiles.ContainsKey(path)).ToDictionary(path => path, path => import.OriginalFiles[path]);
        Check(game.WithFiles(removed).WithFiles(files), root, import);
        // Plik z poprzedniego zapisu zostaje tylko wtedy, gdy ten model już go zawierał przy eksporcie.
        archive.SetModel(root, files, (path, content) => import.OriginalFiles.TryGetValue(path, out var known) && known.AsSpan().SequenceEqual(content));
        archive.Write(game);
        CheckSaved(modPath, files);
        return new(root, [.. files.Keys.Order(StringComparer.OrdinalIgnoreCase)]);
    }

    public IReadOnlyList<string>? FindLosses(IResourceLibrary library, ResourceFile file, Func<string, bool> isNew)
    {
        var source = ReadGame((ResourceLibrary)library, file, out _, isNew);
        if (!isNew(source.GeometryFile.Path) && source.Clips.Count == 0)
            return null;
        var (scene, _) = new ModelExporter(source, animator).Export();
        var importer = new ModelImporter(source, GltfReader.Read(GltfWriter.Write(scene)), animator, decode, new Dictionary<string, int>());
        return
        [
            .. importer.Changes.Where(change => change.State != ModelChangeState.Same).Select(change => $"{change.Kind} {change.Name}: {change.State} {change.Details}".TrimEnd()),
            .. importer.Notes.Select(note => note.Text), .. importer.Questions.Select(question => question.Text), .. importer.Files.Keys,
        ];
    }

    public IReadOnlyList<string> FindSaved(IResourceLibrary library, ResourceFile file)
    {
        var game = (ResourceLibrary)library;
        var mods = FindMods(game).Where(mod => mod.Archive.FindModelFiles().Any()).ToArray();
        if (mods.Length == 0)
            return [];
        var used = FindFiles(game, file);
        return [.. mods.Where(mod => mod.Archive.HasModel(file.Path, used)).Select(mod => mod.Path)];
    }

    public RestoreSummary Restore(IResourceLibrary library, ResourceFile file)
    {
        var game = (ResourceLibrary)library;
        // Zmieniony model może mieć inne pliki niż oryginał, a wrócić muszą jedne i drugie.
        var used = FindFiles(game, file);
        used.UnionWith(FindFiles(FindOriginal(game), file));
        var (files, mods, gone) = (new SortedSet<string>(StringComparer.OrdinalIgnoreCase), new List<string>(), new HashSet<(string Mod, string File)>());
        foreach (var (path, archive) in FindMods(game).Where(mod => mod.Archive.HasModel(file.Path, used)))
        {
            var removed = archive.RemoveModel(file.Path, used);
            archive.Write(library);
            mods.Add(path);
            files.UnionWith(removed);
            gone.UnionWith(removed.Where(name => !archive.Contains(name)).Select(name => (path, name.ToUpperInvariant())));
        }
        var others = used.Select(game.GetFile).OfType<ResourceFile>()
            .Select(now => now.Versions.FirstOrDefault(version => !gone.Contains((version.Source.Path, now.Path.ToUpperInvariant()))))
            .Where(version => version?.Source.Kind == ResourceSourceKind.Extra).Select(version => version!.Source.Name);
        return new([.. files], mods, [.. others.Distinct().Order(StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>Mody, które utworzył program.</summary>
    internal static IEnumerable<(string Path, ModArchive Archive)> FindMods(ResourceLibrary library)
    {
        foreach (var path in library.GetFile(ModArchive.Marker)?.Versions.Select(version => version.Source.Path) ?? [])
        {
            ModArchive archive;
            try
            {
                archive = new(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                continue; // Cudzy plik o tej samej nazwie w środku albo mod usunięty po odczycie spisu.
            }
            yield return (path, archive);
        }
    }

    /// <summary>Spis, w którym nie ma niczego, co zapisały modele z edytora. To samo zostanie w grze po ich wycofaniu.</summary>
    internal static ResourceLibrary FindOriginal(ResourceLibrary game)
    {
        var mods = FindMods(game).ToArray();
        var changed = new Dictionary<string, Dictionary<string, byte[]?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, archive) in mods)
            changed[path] = archive.FindModelFiles().ToDictionary(file => file.Name, file => file.Before, StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in changed.Values.SelectMany(model => model.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            if (game.GetFile(name) is { } file && changed.GetValueOrDefault(file.Winner.Source.Path)?.ContainsKey(name) == true)
                foreach (var version in file.Versions)
                {
                    var isChanged = changed.TryGetValue(version.Source.Path, out var model) && model.ContainsKey(name);
                    if ((isChanged ? model![name] : game.Read(file, version, bytes => bytes)) is not { } before)
                        continue; // Przed modelem nie było tego pliku w tym modzie, więc liczy się następna wersja.
                    files[name] = before;
                    break;
                }
        return files.Count == 0 ? game : game.WithFiles(files);
    }

    /// <summary>Pliki, które dołożyły modele z edytora i których bez nich by nie było. Spis z <see cref="FindOriginal"/> nadal je ma, bo nie ma ich czym zastąpić.</summary>
    internal static IReadOnlySet<string> FindAdded(ResourceLibrary game) =>
        FindMods(game).SelectMany(mod => mod.Archive.FindModelFiles().Where(file => file.Before is null)).Select(file => file.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Pliki, z których składa się obiekt, razem z animacjami.</summary>
    private static HashSet<string> FindFiles(ResourceLibrary library, ResourceFile file)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { file.Path };
        try
        {
            if (library.GetFile(file.Path) is { } known)
                _ = OpenGame(library, known, files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Uszkodzony model też da się wycofać: wystarczy to, co udało się przeczytać.
        }
        return files;
    }

    /// <summary>Model w takim stanie, w jakim jest teraz w grze, i wszystkie pliki, z których się składa.</summary>
    /// <param name="isWanted">Wybiera animacje. Bez tego są wszystkie.</param>
    internal static ExchangeSource ReadGame(ResourceLibrary library, ResourceFile file, out IReadOnlyDictionary<string, byte[]> files, Func<string, bool>? isWanted = null)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source = OpenGame(library, file, used, isWanted);
        files = used.ToDictionary(path => path, path => library.Read(library.GetFile(path)!, bytes => bytes), StringComparer.OrdinalIgnoreCase);
        return source;
    }

    /// <summary>Wersja modelu, którą zapisało w modzie SHANTIRI, albo null, gdy siatka, materiały i szkielet są takie jak w oryginale.</summary>
    /// <param name="clean">Spis z <see cref="FindOriginal"/>.</param>
    internal static ModelCopy? FindCopy(ResourceLibrary game, ResourceLibrary clean, ResourceFile model)
    {
        if (game == clean || game.GetFile(model.Path) is not { } file)
            return null;
        _ = ReadGame(game, file, out var used, _ => false);
        // Zestaw animacji bywa wspólny dla kilku jednostek, więc ruch zostaje z gry.
        var files = used.Where(known => game.GetFile(known.Key)?.ObjectType != "AnimSet").OrderBy(known => known.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        if (files.All(known => IsSame(clean, known.Key, known.Value)))
            return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, content) in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path));
            hash.AppendData(content);
        }
        var version = Convert.ToHexString(hash.GetHashAndReset())[..8];
        return new($"{ModelKitStore.Clean(model.ShortName, "Model")} z moda {version}{ExchangeNotes.Extension}", ExchangeNotes.Write(file, [], files));
    }

    /// <param name="used">Dostaje ścieżki otwartych plików, także wtedy, gdy odczyt się nie uda.</param>
    private static ExchangeSource OpenGame(ResourceLibrary library, ResourceFile file, HashSet<string> used, Func<string, bool>? isWanted = null)
    {
        var animations = library.FindAnimations(file, library.ReadObject(file)).Where(animation => !animation.IsEffect).ToArray();
        ClipLink[] clips = [.. animations.Select(animation => animation.Field.Link is { } link ? new ClipLink(animation.Name, link.Path, link.ObjectId)
                : animation.Field.Object is { Id: { } id } ? new ClipLink(animation.Name, file.Path, id) : null).OfType<ClipLink>()
            .DistinctBy(clip => (clip.Path, clip.Id)).Where(clip => isWanted is null || isWanted($"{clip.Path}#{clip.Id}"))];
        var source = new ExchangeSource(library.WithObserver(opened => used.Add(opened.Path)), file, clips);
        // Zestawy dla nowych animacji i dla kopii, z których korzysta tylko ten obiekt.
        foreach (var set in animations.Select(animation => animation.Set).OfType<ResourceFile>())
            used.Add(set.Path);
        return source;
    }

    internal static bool IsSame(ResourceLibrary game, string path, byte[] content) =>
        game.GetFile(path) is { } file && game.Read(file, bytes => bytes.AsSpan().SequenceEqual(content) ? "" : null) is not null;

    /// <summary>Pliki, które od eksportu zmienił ktoś inny.</summary>
    private static IEnumerable<ImportNote> FindConflicts(ResourceLibrary game, ResourceFile file, IReadOnlyDictionary<string, byte[]> original, IEnumerable<string> changed)
    {
        foreach (var path in changed)
            if (original.TryGetValue(path, out var before) && game.GetFile(path) is { } now && !IsOwn(now) && !IsSame(game, path, before))
                yield return new($"Od eksportu zmienił się plik {now.Name} ({now.Winner.Source.Name}). Zapis zastąpi go wersją z chwili eksportu razem z twoimi zmianami.", false);

        bool IsOwn(ResourceFile now)
        {
            try
            {
                return now.Winner.Source.Kind == ResourceSourceKind.Extra && new ModArchive(now.Winner.Source.Path).GetModelFiles(file.Path).Contains(now.Path, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return false;
            }
        }
    }

    /// <summary>Inne obiekty, które zmienią się razem z tym. Szuka w górę przez pliki modelu, aż wyjdzie poza nie.</summary>
    private static List<string> FindUsers(ResourceLibrary game, ResourceFile root, IReadOnlyDictionary<string, byte[]> original, IEnumerable<string> changed)
    {
        var (done, result) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.Path }, new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
        var waiting = new Queue<string>(changed.Where(path => !path.Equals(root.Path, StringComparison.OrdinalIgnoreCase)));
        while (waiting.TryDequeue(out var path))
            if (done.Add(path) && game.GetFile(path) is { } file)
                foreach (var user in game.GetUsers(file))
                    if (original.ContainsKey(user.Path))
                        waiting.Enqueue(user.Path);
                    else if (!user.Path.StartsWith(ModelEdits.ProgramFolder, StringComparison.OrdinalIgnoreCase))
                        result.Add(user.Path);
        return [.. result];
    }

    /// <summary>Czyta gotowe pliki tak, jak zrobi to gra, zanim trafią do moda.</summary>
    private static void Check(ResourceLibrary library, string root, ModelImport import)
    {
        var file = library.GetFile(root) ?? throw Failed("nowego obiektu nie ma w spisie");
        var (wanted, found) = (import.Library.ReadModel(import.File, import.Library.ReadObject(import.File)), library.ReadModel(file, library.ReadObject(file)));
        if (wanted is null || found is null || wanted.Parts.Count != found.Parts.Count || wanted.Skeleton?.Bones.Count != found.Skeleton?.Bones.Count
            || wanted.Parts.Zip(found.Parts).Any(pair => !pair.First.Mesh.Vertices.AsSpan().SequenceEqual(pair.Second.Mesh.Vertices) || !pair.First.Mesh.Indices.AsSpan().SequenceEqual(pair.Second.Mesh.Indices)))
            throw Failed("model po odczytaniu różni się od podglądu");
        if (wanted.Problems.Count < found.Problems.Count)
            throw Failed(found.Problems[^1]);
        foreach (var animation in library.FindAnimations(file, library.ReadObject(file)).Where(animation => animation.Field.Link?.File is not null))
            if (library.ReadObject(animation.Field)?.ContentFile is { } data)
                library.Read(data, GrannyReader.ReadClip);

        static InvalidDataException Failed(string reason) => new($"Program sprawdził gotowe pliki i coś się nie zgadza: {reason}. Mod się nie zmienił.");
    }

    internal static void CheckSaved(string modPath, IReadOnlyDictionary<string, byte[]> files)
    {
        var entries = ZipArchiveReader.ReadEntries(modPath).ToDictionary(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, content) in files)
            if (!entries.TryGetValue(path, out var entry) || !ZipArchiveReader.Open(modPath, entry.LocalHeader).ToArray().AsSpan().SequenceEqual(content))
                throw new InvalidDataException($"Plik {path} w modzie jest inny niż zapisywany. Sprawdź, czy na dysku jest miejsce, i zapisz jeszcze raz.");
    }

    /// <summary>Dopisek z typem, na przykład .(Character).xdb.</summary>
    private static string FindEnding(string name) => name.IndexOf(".(", StringComparison.Ordinal) is > 0 and var start ? name[start..] : Path.GetExtension(name);

    // Edytor może jeszcze zapisywać plik.
    private static byte[] ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[file.Length];
        file.ReadExactly(content);
        return content;
    }

    // Edytor może właśnie czytać poprzednią wersję, więc nowa pojawia się od razu cała.
    private static void WriteFile(string path, byte[] content)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }
}
