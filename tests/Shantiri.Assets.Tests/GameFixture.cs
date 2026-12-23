using System.IO.Compression;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

/// <summary>Folder gry z archiwami utworzonymi w kodzie. Prawdziwych plików gry tu nie ma.</summary>
internal sealed class GameFixture : IDisposable
{
    public static readonly DateTime Old = new(2006, 5, 1, 12, 0, 0);
    public static readonly DateTime New = new(2007, 9, 10, 18, 5, 30);

    public string Path { get; } = Directory.CreateTempSubdirectory("shantiri-").FullName;

    public string AddArchive(string path, params (string Name, string Content, DateTime Time)[] files)
    {
        var full = Prepare(path);
        using var archive = ZipFile.Open(full, ZipArchiveMode.Create);
        foreach (var (name, content, time) in files)
        {
            var entry = archive.CreateEntry(name);
            entry.LastWriteTime = time;
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes(content));
        }
        return full;
    }

    public void AddLoose(string path, byte[] content) => File.WriteAllBytes(Prepare(System.IO.Path.Combine("data", path)), content);

    public void AddLoose(string path, string content, DateTime time)
    {
        var full = Prepare(System.IO.Path.Combine("data", path));
        File.WriteAllText(full, content);
        File.SetLastWriteTime(full, time);
    }

    public IResourceLibrary Load() => new GameFileReader().Load(GameFolder.Check(Path), TestContext.Current.CancellationToken);

    public void Dispose() => Directory.Delete(Path, recursive: true);

    private string Prepare(string path)
    {
        var full = System.IO.Path.Combine(Path, path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        return full;
    }
}
