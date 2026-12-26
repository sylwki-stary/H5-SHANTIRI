using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Lista jednostek z gry z szukaniem.</summary>
internal sealed class UnitPicker : INotifyPropertyChanged
{
    private TemplateRow[] _all = [];
    private IResourceLibrary? _library;
    private string? _unit;
    private bool _isFilling;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Zmieniła się lista albo zaznaczenie.</summary>
    public event Action? Changed;

    /// <summary>Szukany tekst w nazwach jednostek.</summary>
    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    public IReadOnlyList<TemplateRow> Units { get; private set; } = [];
    public string UnitsText { get; private set; } = "";

    public TemplateRow? Unit
    {
        get => _isFilling ? null : Units.FirstOrDefault(row => row.File.Path == _unit);
        set
        {
            if (value is null || value.File.Path == _unit)
                return;
            _unit = value.File.Path;
            Notify();
        }
    }

    /// <summary>Wybrana jednostka, także gdy szukany tekst jej teraz nie pokazuje.</summary>
    public TemplateRow? Chosen => _all.FirstOrDefault(row => row.File.Path == _unit);

    public void Follow(IResourceLibrary? library)
    {
        _library = library;
        // Podczas odświeżania typy nie są jeszcze znane, więc lista zostaje.
        if (library is null or { HasLinks: true } || _all.Length == 0)
            _all = [.. (library?.Files ?? []).Where(file => file.ObjectType == "Character").Select(file => new TemplateRow(file, file.ShortName, file.Folder))
                .OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        Filter();
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Lista gubi na stałe zaznaczenie, które dostała, zanim ma jego pozycję. Dlatego najpierw je oddaje, a dostaje na końcu.
        _isFilling = true;
        PropertyChanged?.Invoke(this, new(nameof(Unit)));
        Units = [.. _all.Where(row => words.All(word => row.File.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        PropertyChanged?.Invoke(this, new(nameof(Units)));
        _isFilling = false;
        UnitsText = Units.Count > 0 ? "" : _library is { HasLinks: true } ? "Brak jednostek o tej nazwie." : "Jednostki pojawią się, gdy skończy się odczyt powiązań między plikami.";
        Notify();
    }

    private void Notify()
    {
        PropertyChanged?.Invoke(this, new(null));
        Changed?.Invoke();
    }
}
