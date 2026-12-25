using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>
/// Plik .shantiri obok modelu: skąd pochodzi i jak wyglądał w chwili eksportu. Dzięki niemu program wie, co się zmieniło, także wtedy,
/// gdy zmiany są już w modzie.
/// </summary>
internal static class ExchangeNotes
{
    public const string Extension = ".shantiri";
    private const int Format = 1;
    private const string InfoName = "eksport.json", FilesFolder = "pliki/";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Info(int Format, string Object, IReadOnlyList<ClipLink> Clips);

    public static byte[] Write(ResourceFile file, IReadOnlyList<ClipLink> clips, IReadOnlyDictionary<string, byte[]> files)
    {
        using var result = new MemoryStream();
        using (var archive = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
        {
            Add(InfoName, JsonSerializer.SerializeToUtf8Bytes(new Info(Format, file.Path, clips), Options));
            foreach (var (path, content) in files)
                Add(FilesFolder + path, content);

            void Add(string name, byte[] content)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return result.ToArray();
    }

    /// <summary>Model w takim stanie, w jakim był przy eksporcie.</summary>
    /// <exception cref="InvalidDataException">Plik jest uszkodzony albo powstał w nowszej wersji programu.</exception>
    public static ExchangeSource Read(string path, out IReadOnlyDictionary<string, byte[]> files)
    {
        using var archive = ZipFile.OpenRead(path);
        var info = ReadInfo(archive);
        files = ReadFiles(archive);
        var library = ResourceLibrary.Empty.WithFiles(files);
        return new(library, library.GetFile(info.Object) ?? throw Broken(), info.Clips);
    }

    /// <summary>Ścieżka obiektu, z którego powstał eksport, albo null, gdy pliku nie ma lub nie da się go odczytać.</summary>
    public static string? ReadObjectPath(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return ReadInfo(archive).Object;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Same pliki modelu.</summary>
    /// <exception cref="InvalidDataException">Plik jest uszkodzony.</exception>
    public static IReadOnlyDictionary<string, byte[]> ReadFiles(byte[] content)
    {
        using var archive = new ZipArchive(new MemoryStream(content));
        return ReadFiles(archive);
    }

    private static Dictionary<string, byte[]> ReadFiles(ZipArchive archive)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
            if (entry.FullName.StartsWith(FilesFolder, StringComparison.Ordinal))
                files[entry.FullName[FilesFolder.Length..]] = ReadEntry(entry);
        return files;
    }

    private static Info ReadInfo(ZipArchive archive)
    {
        try
        {
            var info = archive.GetEntry(InfoName) is { } entry ? JsonSerializer.Deserialize<Info>(ReadEntry(entry)) : null;
            return info is null ? throw Broken() : info.Format > Format ? throw new InvalidDataException("Ten eksport powstał w nowszej wersji programu.") : info;
        }
        catch (JsonException)
        {
            throw Broken();
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }

    private static InvalidDataException Broken() => new("Zapiski programu obok modelu są uszkodzone. Wyeksportuj model jeszcze raz.");
}
