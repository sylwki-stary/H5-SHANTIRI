using System.IO.Compression;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>Zapisuje mod H5U, czyli zwykły ZIP. Dokłada pliki tylko do modów, które sam utworzył.</summary>
internal static class ModArchive
{
    // Po tym pliku program poznaje swój mod. Komentarza w ZIP być nie może: gra szuka spisu w ostatnich 22 bajtach.
    // H5-Render: docs/engine/02-files.md §2, VA 0047BEA0.
    private const string Marker = "shantiri.txt";

    /// <exception cref="InvalidDataException">Pod tą ścieżką jest cudzy mod albo gra nie przyjęłaby nowych plików.</exception>
    public static void Save(string path, IReadOnlyDictionary<string, byte[]> files, IResourceLibrary library)
    {
        var now = DateTime.Now;
        var kept = new List<ZipEntry>();
        if (File.Exists(path))
        {
            var entries = ZipArchiveReader.ReadEntries(path);
            if (!entries.Exists(entry => entry.Name == Marker))
                throw new InvalidDataException($"Mod {Path.GetFileName(path)} nie powstał w SHANTIRI, więc program go nie zmieni. Podaj inną nazwę.");
            kept.AddRange(entries.Where(entry => !entry.IsDirectory && entry.Name != Marker && !files.ContainsKey(entry.Name)));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Mod zmienia się dopiero wtedy, gdy cały nowy plik jest na dysku.
        var temporary = path + ".tmp";
        try
        {
            using (var archive = new ZipArchive(File.Create(temporary), ZipArchiveMode.Create, leaveOpen: false, ZipArchiveReader.SystemAnsi))
            {
                Add(archive, Marker, now, Encoding.UTF8.GetBytes("Mod utworzony w programie SHANTIRI.\r\n"));
                foreach (var entry in kept)
                    Add(archive, entry.Name, ResourceVersion.ToDateTime(entry.DosTime) ?? now, ZipArchiveReader.Open(path, entry.LocalHeader).ToArray());
                foreach (var (name, content) in files)
                    Add(archive, name, FindTime(name), content);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        // Wygrywa plik z nowszą datą, a przy równej ten wczytany wcześniej. H5-Render: docs/pseudocode/files.md §3, VA 009DEF50.
        DateTime FindTime(string name)
        {
            if (library.GetFile(name)?.Winner is not { } winner || GameFileReader.ToDosTime(now) > winner.DosTime)
                return now;
            // ZIP zapisuje czas co 2 sekundy.
            return winner.Modified?.AddSeconds(2) is { } time && GameFileReader.ToDosTime(time) > winner.DosTime
                ? time
                : throw new InvalidDataException($"Plik {name} z {winner.Source.Name} ma datę, od której nie da się zapisać nowszej, więc gra pominęłaby zmianę.");
        }
    }

    private static void Add(ZipArchive archive, string name, DateTime time, byte[] content)
    {
        var entry = archive.CreateEntry(name);
        entry.LastWriteTime = time;
        using var stream = entry.Open();
        stream.Write(content);
    }
}
