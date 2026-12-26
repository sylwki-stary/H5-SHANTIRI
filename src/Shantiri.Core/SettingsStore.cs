using System.Text.Json;

namespace Shantiri.Core;

public sealed record AppSettings
{
    public string? GameFolder { get; init; }
    public bool SharpTextures { get; init; }

    /// <summary>Od 0 do 1. Na początku taka, jaką gra daje efektom dźwiękowym.</summary>
    // H5-Render: docs/pseudocode/sound.md §6
    public float SoundVolume { get; init; } = 0.75f;
    public bool AnimationSounds { get; init; } = true;
    public bool SceneMusic { get; init; } = true;
    public GraphicsSettings Graphics { get; init; } = new();
    public CacheSize Cache { get; init; }
    public Workspace Workspace { get; init; } = new();
}

/// <summary>Zapisuje ustawienia w pliku settings.json, projekty obiektów mapy w projects.json, a projekty ruchów w moves.json, w katalogu danych programu.</summary>
public sealed class SettingsStore(string dataDirectory)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path = Path.Combine(dataDirectory, "settings.json");
    private readonly string _projectsPath = Path.Combine(dataDirectory, "projects.json");
    private readonly string _movesPath = Path.Combine(dataDirectory, "moves.json");

    /// <summary>Każdy projekt ma w tym folderze swój własny.</summary>
    public string ProjectsFolder { get; } = Path.GetFullPath(Path.Combine(dataDirectory, "Projects"));

    /// <summary>Zestawy części jednostek, każdy we własnym folderze.</summary>
    public string KitsFolder { get; } = Path.GetFullPath(Path.Combine(dataDirectory, "Kits"));

    /// <summary>Biblioteka części wspólna dla wszystkich zestawów.</summary>
    public string LibraryFolder { get; } = Path.GetFullPath(Path.Combine(dataDirectory, "Library"));

    /// <summary>Zwraca ustawienia domyślne, gdy pliku nie ma. Gdy jest nieczytelny, podaje też przyczynę.</summary>
    public AppSettings Load(out string? error) => Read<AppSettings>(_path, out error);

    /// <summary>Projekty obiektów mapy. Nieczytelny plik zostaje pod inną nazwą, żeby następny zapis go nie zniszczył.</summary>
    public MapObjectProjects LoadProjects(out string? error) => ReadWork<MapObjectProjects>(_projectsPath, out error);

    /// <summary>Projekty ruchów. Nieczytelny plik też zostaje pod inną nazwą.</summary>
    public MoveProjects LoadMoves(out string? error) => ReadWork<MoveProjects>(_movesPath, out error).Upgrade();

    private static T ReadWork<T>(string path, out string? error) where T : new()
    {
        var work = Read<T>(path, out error);
        if (error is null)
            return work;
        try
        {
            File.Copy(path, Path.ChangeExtension(path, ".damaged.json"), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error += $" {e.Message}";
        }
        return work;
    }

    /// <summary>Zwraca przyczynę niepowodzenia albo null.</summary>
    public string? Save(AppSettings settings) => Write(_path, settings);

    /// <summary>Zwraca przyczynę niepowodzenia albo null.</summary>
    public string? Save(MapObjectProjects projects) => Write(_projectsPath, projects);

    /// <summary>Zwraca przyczynę niepowodzenia albo null.</summary>
    public string? Save(MoveProjects moves) => Write(_movesPath, moves);

    private static T Read<T>(string path, out string? error) where T : new()
    {
        error = null;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            error = e.Message;
        }
        return new();
    }

    private string? Write<T>(string path, T content)
    {
        try
        {
            Directory.CreateDirectory(dataDirectory);
            // Najpierw plik obok, potem podmiana: przerwany zapis nie niszczy pliku.
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(content, Json));
            File.Move(temporary, path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
