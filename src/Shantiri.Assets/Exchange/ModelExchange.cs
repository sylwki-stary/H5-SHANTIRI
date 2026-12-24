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
        // Bez zapisków, na przykład dla modelu z internetu, punktem odniesienia jest to, co jest teraz w grze.
        var source = IsExportOf(file, path) ? ExchangeNotes.Read(Path.ChangeExtension(path, ExchangeNotes.Extension), out original) : ReadGame(game, file, out original);
        var importer = new ModelImporter(source, scene, animator, decode, answers);
        // Mod może już mieć kopie z poprzedniego zapisu, a podgląd ma pokazać to, co jest w pliku teraz.
        var before = game.WithFiles(original);
        var ready = before.WithFiles(importer.Files);
        return new(ready.GetFile(file.Path) ?? file, ready, importer.Changes, [.. importer.Notes, .. FindConflicts(game, file, original, importer.Files.Keys)],
            importer.Questions, FindUsers(game, file, original, importer.Files.Keys))
        {
            Game = game, Files = importer.Files, OriginalFiles = original, Original = before,
            IsInGame = importer.Files.Count > 0 && importer.Files.All(changed => IsSame(game, changed.Key, changed.Value)),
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

    public bool HasSaved(ResourceFile file, string modPath)
    {
        try
        {
            return File.Exists(modPath) && new ModArchive(modPath).GetModelFiles(file.Path).Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    public IReadOnlyList<string> Restore(IResourceLibrary library, ResourceFile file, string modPath)
    {
        var archive = new ModArchive(modPath);
        var files = archive.RemoveModel(file.Path);
        archive.Write(library);
        return files;
    }

    /// <summary>Model w takim stanie, w jakim jest teraz w grze, i wszystkie pliki, z których się składa.</summary>
    /// <param name="isWanted">Wybiera animacje. Bez tego są wszystkie.</param>
    private static ExchangeSource ReadGame(ResourceLibrary library, ResourceFile file, out IReadOnlyDictionary<string, byte[]> files, Func<string, bool>? isWanted = null)
    {
        var animations = library.FindAnimations(file, library.ReadObject(file)).Where(animation => !animation.IsEffect).ToArray();
        ClipLink[] clips = [.. animations.Select(animation => animation.Field.Link is { } link ? new ClipLink(animation.Name, link.Path, link.ObjectId)
                : animation.Field.Object is { Id: { } id } ? new ClipLink(animation.Name, file.Path, id) : null).OfType<ClipLink>()
            .DistinctBy(clip => (clip.Path, clip.Id)).Where(clip => isWanted is null || isWanted($"{clip.Path}#{clip.Id}"))];
        var used = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var source = new ExchangeSource(library.WithObserver(opened => used.TryAdd(opened.Path, [])), file, clips);
        // Zestawy dla nowych animacji i dla kopii, z których korzysta tylko ten obiekt.
        foreach (var set in animations.Select(animation => animation.Set).OfType<ResourceFile>())
            used.TryAdd(set.Path, []);
        foreach (var path in used.Keys)
            used[path] = library.Read(library.GetFile(path)!, bytes => bytes);
        files = used;
        return source;
    }

    private static bool IsSame(ResourceLibrary game, string path, byte[] content) =>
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

    private static void CheckSaved(string modPath, IReadOnlyDictionary<string, byte[]> files)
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
