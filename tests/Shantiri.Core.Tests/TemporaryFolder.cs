namespace Shantiri.Core.Tests;

internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("shantiri-").FullName;

    public string Create(string name) => Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;

    public string CreateGame()
    {
        var data = Create(System.IO.Path.Combine("game", "data"));
        File.WriteAllBytes(System.IO.Path.Combine(data, "data.pak"), []);
        return System.IO.Path.GetDirectoryName(data)!;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
