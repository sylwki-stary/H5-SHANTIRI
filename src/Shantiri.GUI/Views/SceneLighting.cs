using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Światło podglądu: lista z gry i to, które jest wybrane.</summary>
internal sealed class SceneLighting : INotifyPropertyChanged
{
    private IResourceLibrary? _library;
    private LightChoice? _scene;  // Światło otwartej sceny. Stoi na początku listy.
    private LightChoice? _before; // Wybór sprzed otwarcia sceny.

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
        ShowScene(null);
        _library = library;
        var chosen = SelectedLight.File?.Path;
        var files = library is { HasLinks: true } ? library.Find(new() { ObjectType = "AmbientLight" }).Files : [];
        Lights = files.Count == 0 ? [LightChoice.BuiltIn] : [.. files.Select(file => new LightChoice(file))];
        SelectedLight = Lights.FirstOrDefault(light => light.File is { } file && file.Path == chosen)
            ?? Lights.FirstOrDefault(light => light.File is { Name: "0_Default_AmbientLight.xdb" })
            ?? Lights[0];
        PropertyChanged?.Invoke(this, new(null));
    }

    /// <summary>Dokłada do listy światło sceny i od razu je wybiera. Po scenie wraca poprzedni wybór.</summary>
    public void ShowScene(SceneLight? light)
    {
        if (light == _scene?.Light)
            return;
        var games = Lights.Where(choice => choice != _scene);
        _before = _scene is null || SelectedLight != _scene ? SelectedLight : _before;
        _scene = light is null ? null : new(null, light);
        Lights = _scene is null ? [.. games] : [_scene, .. games];
        SelectedLight = _scene ?? _before ?? Lights[0];
        PropertyChanged?.Invoke(this, new(null));
    }

    private async void ReadLight(LightChoice choice)
    {
        var library = _library;
        var (light, problem) = (choice.Light ?? SceneLight.Default, choice.Light?.Problem ?? "");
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

/// <summary>Światło do wyboru: plik z gry, światło otwartej sceny albo wbudowane, gdy plików nie ma.</summary>
internal sealed record LightChoice(ResourceFile? File, SceneLight? Light = null)
{
    public static LightChoice BuiltIn { get; } = new((ResourceFile?)null);

    public string Name => Light is not null ? $"Z tej sceny: {Path.GetFileNameWithoutExtension(Light.Name)}" : File is null ? SceneLight.Default.Name : Path.GetFileNameWithoutExtension(File.Name);

    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}
