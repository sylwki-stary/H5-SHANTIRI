using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Światło podglądu: lista z gry i to, które jest wybrane.</summary>
internal sealed class SceneLighting : INotifyPropertyChanged
{
    private IResourceLibrary? _library;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Światła z gry. Bez spisu typów jest tylko jedno, wbudowane.</summary>
    public IReadOnlyList<LightChoice> Lights { get; private set; } = [LightChoice.BuiltIn];

    public LightChoice SelectedLight
    {
        get;
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is null)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(SelectedLight)));
            ReadLight(value);
        }
    } = LightChoice.BuiltIn;

    public SceneLight Light { get; private set; } = SceneLight.Default;
    public string Problem { get; private set; } = "";

    /// <summary>Zmienia listę świateł na te z nowego spisu. Wybrane zostaje, jeśli nadal jest.</summary>
    public void Find(IResourceLibrary? library)
    {
        _library = library;
        var chosen = SelectedLight.File?.Path;
        var files = library is { HasLinks: true } ? library.Find(new() { ObjectType = "AmbientLight" }).Files : [];
        Lights = files.Count == 0 ? [LightChoice.BuiltIn] : [.. files.Select(file => new LightChoice(file))];
        SelectedLight = Lights.FirstOrDefault(light => light.File is { } file && file.Path == chosen)
            ?? Lights.FirstOrDefault(light => light.File is { Name: "0_Default_AmbientLight.xdb" })
            ?? Lights[0];
        PropertyChanged?.Invoke(this, new(null));
    }

    private async void ReadLight(LightChoice choice)
    {
        var library = _library;
        var (light, problem) = (SceneLight.Default, "");
        if (choice.File is { } file && library is not null)
        {
            try
            {
                light = await Task.Run(() => library.ReadLight(file));
                problem = light.Problem;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problem = $"Nie odczytano światła {choice.Name}, więc użyto wbudowanego. {e.Message}";
            }
        }
        if (choice != SelectedLight)
            return;
        (Light, Problem) = (light, problem);
        PropertyChanged?.Invoke(this, new(nameof(Light)));
        PropertyChanged?.Invoke(this, new(nameof(Problem)));
    }
}

/// <summary>Światło do wyboru: plik z gry albo wbudowane, gdy plików nie ma.</summary>
internal sealed record LightChoice(ResourceFile? File)
{
    public static LightChoice BuiltIn { get; } = new((ResourceFile?)null);

    public string Name => File is null ? SceneLight.Default.Name : Path.GetFileNameWithoutExtension(File.Name);

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}
