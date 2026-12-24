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
    public Workspace Workspace { get; init; } = new();
}

/// <summary>Zapisuje ustawienia w pliku settings.json w katalogu danych programu.</summary>
public sealed class SettingsStore(string dataDirectory)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path = Path.Combine(dataDirectory, "settings.json");

    /// <summary>Zwraca ustawienia domyślne, gdy pliku nie ma. Gdy jest nieczytelny, podaje też przyczynę.</summary>
    public AppSettings Load(out string? error)
    {
        error = null;
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            error = e.Message;
        }
        return new();
    }

    /// <summary>Zwraca przyczynę niepowodzenia albo null.</summary>
    public string? Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(dataDirectory);
            // Najpierw plik obok, potem podmiana: przerwany zapis nie niszczy ustawień.
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Json));
            File.Move(temporary, _path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
