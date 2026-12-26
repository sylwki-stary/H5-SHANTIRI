using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Database;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Zamienia plik z dysku na pliki gry. Każdy wskazany plik dostaje własny folder, więc niczego nie zastępuje.</summary>
internal sealed class FileImporter(ResourceLibrary library)
{
    private const string Folder = "Shantiri/Nowe";

    // Plik XDB z cudzego moda może prowadzić daleko, a do jednego obiektu nigdy nie trzeba tylu plików.
    private const int MaxFiles = 2000;

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _notes = [];

    /// <param name="scale">Wielkość modelu z edytora grafiki względem pliku.</param>
    public ImportedFile Import(string path, string type, ResourceFile? old, Func<byte[], TextureImage>? decode, float scale = 1)
    {
        var name = Path.GetFileName(path);
        var stem = ModelEdits.Clean(name.Split('.')[0]);
        var folder = FindFolder(stem);
        var content = File.ReadAllBytes(path);
        var target = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xdb" => ImportObject(path, $"{folder}/{ModelEdits.Clean(name)}", type, content),
            ".glb" when type == "Model" => ModelBuilder.Build(library, path, folder, stem, scale, decode, _files, _notes),
            ".wav" or ".ogg" when type == "Sound" => ImportSound(folder, stem, content, old),
            _ when type == "Texture" => ImportTexture(folder, stem, content, old, decode),
            _ => throw new InvalidDataException($"Tu pasuje tylko plik XDB z obiektem typu {type}{(type == "Sound" ? " albo nagranie WAV lub OGG" : type == "Model" ? " albo model z edytora grafiki (.glb)" : "")}."),
        };
        return new(target, _files, _notes);
    }

    // H5-Render: docs/engine/05-ndb-classes.md (SAnimSet, VA 009B2440)
    public ImportedFile CreateAnimationSet(ResourceFile clip, IReadOnlyList<string> names)
    {
        var name = ModelEdits.Clean(clip.ShortName);
        var target = $"{FindFolder(name)}/{name}.(AnimSet).xdb";
        var items = names.Select(kind => $"\t\t<Item>\r\n\t\t\t<Kind>{kind}</Kind>\r\n\t\t\t<Anim href=\"/{clip.Path}#xpointer(/BasicSkelAnim)\"/>\r\n\t\t</Item>\r\n");
        _files[target] = Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<AnimSet>\r\n\t<animations>\r\n{string.Concat(items)}\t</animations>\r\n</AnimSet>\r\n");
        return new(target, _files, _notes);
    }

    private string ImportTexture(string folder, string name, byte[] content, ResourceFile? old, Func<byte[], TextureImage>? decode)
    {
        TextureImage image;
        var format = DdsFormat.Dxt5;
        var isReady = false;
        if (content.AsSpan().StartsWith("DDS "u8))
        {
            image = ResourceLibrary.Parse(content, bytes => DdsReader.Read(bytes, int.MaxValue)).Image;
            format = DdsWriter.FindFormat(content);
            // Rzadkie formaty przechodzą na pełny kolor, bo nazw tych formatów w XDB badania nie podają.
            isReady = TextureObject.IsKnown(format);
            format = isReady ? format : DdsFormat.Argb8888;
        }
        else
        {
            image = PngFile.IsPng(content) ? ResourceLibrary.Parse(content, PngFile.Read) : decode?.Invoke(content) ?? throw new InvalidDataException("Program nie zna tego obrazu.");
            format = DdsWriter.ChooseFormat(image);
        }
        if (!BitOperations.IsPow2(image.Width) || !BitOperations.IsPow2(image.Height))
        {
            var fitted = DdsWriter.FitSize(image);
            _notes.Add($"Obraz miał {image.Width}×{image.Height}. Boki tekstury w grze to potęgi dwójki, więc ma teraz {fitted.Width}×{fitted.Height}.");
            (image, isReady) = (fitted, false);
        }
        _files[$"{folder}/{name}.dds"] = isReady ? content : DdsWriter.Write(image, format);
        var target = $"{folder}/{name}.(Texture).xdb";
        _files[target] = TryOpen(old, "Texture", target) is { } text ? TextureObject.Change(text, $"{name}.dds", format, image.Width, image.Height)
            : TextureObject.Create($"{name}.dds", format, image.Width, image.Height, "WRAP");
        return target;
    }

    // Głośność, zasięg i powtarzanie są w opisie dźwięku, a nie w nagraniu, więc muszą od czegoś pochodzić.
    private string ImportSound(string folder, string name, byte[] content, ResourceFile? old)
    {
        ResourceLibrary.Parse(content, SoundReader.Read);
        var target = $"{folder}/{name}.(Sound).xdb";
        var text = TryOpen(old, "Sound", target)
            ?? throw new InvalidDataException("Najpierw wstaw tu dźwięk z gry. Twoje nagranie weźmie od niego głośność, zasięg i powtarzanie.");
        var id = ModelEdits.CreateId(target);
        _files[$"bin/Sounds/{id}"] = content;
        SetRecording(new(text, text.Root), id);
        _files[target] = text.Write(keepsFolder: true);
        return target;
    }

    /// <summary>Przestawia opis dźwięku na nowe nagranie.</summary>
    internal static void SetRecording(ObjectText sound, string id)
    {
        sound.SetValue("uid", id);
        sound.SetValue("NeedLocalization", "false");
        // Granice pętli dotyczyły starego nagrania.
        foreach (var field in (string[])["StartSamples", "EndingSamples"])
            if (sound.Find(field) is not null)
                sound.SetValue(field, "0");
    }

    /// <summary>Opis z gry gotowy do zmiany pod nową ścieżką.</summary>
    private XdbText? TryOpen(ResourceFile? file, string type, string target)
    {
        if (file is not { Extension: ".xdb" })
            return null;
        // Odnośniki względne muszą prowadzić tam, gdzie prowadziły ze starego folderu.
        var text = new XdbText(file, library.Read(file, bytes => bytes));
        return text.Root.Name == type ? new(new(target, ResourceKind.Other, []), text.Write(keepsFolder: false)) : null;
    }

    private string ImportObject(string path, string target, string type, byte[] content)
    {
        if (new XdbText(new(target, ResourceKind.Other, []), content).Root.Name is var found && found != type)
            throw new InvalidDataException(found.Length == 0 ? "Ten plik XDB jest pusty." : $"W tym pliku jest obiekt typu {found}, a tu pasuje {type}.");
        var missing = new List<string>();
        _files[target] = content;
        Follow(target);
        if (missing.Count > 0)
            _notes.Add($"Nie ma ani w grze, ani obok wskazanego pliku: {string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? $" i {missing.Count - 5} innych" : "")}.");
        return target;

        void Follow(string file)
        {
            foreach (var link in FindLinks(new FileLinks(new(new(file, ResourceKind.Other, []), _files[file]), library.GetFile).Read()))
            {
                if (_files.ContainsKey(link.Path))
                    continue;
                if (FindOnDisk(link.Path, target, path) is not { } known)
                {
                    if (link.File is null)
                        missing.Add(link.Path);
                    continue;
                }
                var bytes = File.ReadAllBytes(known);
                // Plik z rozpakowanej gry jest ten sam, który gra już ma.
                if (link.File is { } same && library.Read(same, old => old.AsSpan().SequenceEqual(bytes) ? "" : null) is not null)
                    continue;
                if (_files.Count >= MaxFiles)
                    throw new InvalidDataException("Ten plik prowadzi do zbyt wielu innych.");
                _files[link.Path] = bytes;
                if (link.Path.EndsWith(".xdb", StringComparison.OrdinalIgnoreCase))
                    Follow(link.Path);
            }
        }

        static IEnumerable<FileLink> FindLinks(IEnumerable<FileLink> links) => links.SelectMany(link => link.IsInline ? FindLinks(link.Links) : link.Path.Length > 0 ? [link] : []);
    }

    /// <summary>
    /// Szuka pliku najpierw obok wskazanego, a potem od korzenia, którym może być każdy folder nad nim. Tak leżą pliki w rozpakowanym modzie.
    /// </summary>
    private static string? FindOnDisk(string link, string target, string path)
    {
        // Ścieżka pochodzi z cudzego pliku, więc nie może wyjść poza folder.
        if (link.Split('/').Any(part => part is "" or "." or ".." || part.Contains(':')))
            return null;
        var above = Path.GetDirectoryName(Path.GetFullPath(path));
        var folder = target[..(target.LastIndexOf('/') + 1)];
        if (link.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            return Find(link[folder.Length..]);
        for (; above is not null; above = Path.GetDirectoryName(above))
            if (Find(link) is { } found)
                return found;
        return null;

        string? Find(string relative) => Path.Combine(above!, relative) is var full && File.Exists(full) ? full : null;
    }

    private string FindFolder(string name)
    {
        for (var number = 1; ; number++)
        {
            var free = number == 1 ? name : $"{name}_{number}";
            if (!library.GetFolders(null, Folder).Contains(free, StringComparer.OrdinalIgnoreCase))
                return $"{Folder}/{free}";
        }
    }
}
