using System.ComponentModel;
using System.Globalization;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Wartość na liście wyboru.</summary>
/// <param name="Source">Obiekt z gry, który ją ma. Puste, gdy wartość jest tylko w tym projekcie.</param>
internal sealed record PropertyOption(ResourceField Value, string Text, string Source)
{
    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Text;
}

/// <summary>Jedna z kilku wartości pola.</summary>
internal sealed record PropertyValue(PropertyEditor Editor, int Index, string Text);

/// <summary>Edytor jednego pola pliku Shared. Zostaje ten sam, gdy zmienia się obiekt, więc pole tekstowe nie gubi kursora.</summary>
internal sealed class PropertyEditor(MapObjectProperty property, Action<ResourceField> change) : INotifyPropertyChanged
{
    private ResourceField? _field;
    private string? _x, _y;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => property.Title;
    public string About => property.About;
    public string FieldName => property.Name;
    public MapObjectPropertyKind Kind => property.Kind;

    /// <summary>Wartości z obiektów gry. Pusta lista, dopóki się nie wczytają.</summary>
    public IReadOnlyList<PropertyOption> Options { get; private set; } = [];

    public bool IsOn
    {
        get => _field?.Text is "true" or "1";
        set => change(property.CreateField(value ? "true" : "false"));
    }

    public string Text
    {
        get;
        set
        {
            field = value;
            var isNumber = TryRead(value, out var number);
            Problem = isNumber ? "" : "Wpisz liczbę całkowitą.";
            PropertyChanged?.Invoke(this, new(nameof(Problem)));
            if (isNumber)
                change(property.CreateField(number.ToString(CultureInfo.InvariantCulture)));
        }
    } = "";

    public string X { get => _x ?? ""; set => SetTile(value, Y); }
    public string Y { get => _y ?? ""; set => SetTile(X, value); }

    public string Problem { get; private set; } = "";

    public PropertyOption? Selected
    {
        get => Options.FirstOrDefault(option => MapObjectProperty.AreSame(option.Value, _field));
        set
        {
            // Przy wymianie listy pole wyboru zgłasza na chwilę brak wyboru.
            if (value is not null)
                change(value.Value);
        }
    }

    public IReadOnlyList<PropertyValue> Values { get; private set; } = [];

    /// <summary>Wybór z listy dokłada wartość, a pole wyboru od razu wraca do pustego.</summary>
    public PropertyOption? Added
    {
        get => null;
        set
        {
            if (value is not null)
                change(property.CreateField([.. MapObjectProperty.ReadValues(_field), value.Value.Text]));
        }
    }

    public void Remove(int index) => change(property.CreateField(MapObjectProperty.ReadValues(_field).Where((_, i) => i != index)));

    public void ShowOptions(IReadOnlyList<PropertyExample> examples)
    {
        Options =
        [
            .. examples.Select(example => new PropertyOption(example.Value, Describe(example), example.Source))
                .OrderBy(option => option.Text, StringComparer.CurrentCultureIgnoreCase),
        ];
        AddCurrent();
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Show(ResourceField? field)
    {
        if (ReferenceEquals(field, _field) && field is not null)
            return;
        _field = field;
        AddCurrent();
        var text = field?.Text ?? "";
        // Wpisane „007” zostaje, dopóki znaczy to samo co pole.
        if (!TryRead(Text, out var typed) || !TryRead(text, out var known) || typed != known)
            SetTextQuietly(text);
        if (property.Kind == MapObjectPropertyKind.Tile)
        {
            var tile = field is null ? default : MapTile.Read(new("", "", [field])).First();
            if (!TryRead(X, out var x) || !TryRead(Y, out var y) || (x, y) != (tile.X, tile.Y))
                (_x, _y) = (tile.X.ToString(CultureInfo.CurrentCulture), tile.Y.ToString(CultureInfo.CurrentCulture));
        }
        Values = [.. MapObjectProperty.ReadValues(field).Select((value, i) => new PropertyValue(this, i, value))];
        PropertyChanged?.Invoke(this, new(null));
    }

    // Setter zmieniłby obiekt, a tu to obiekt zmienił się pierwszy.
    private void SetTextQuietly(string text)
    {
        var quiet = change;
        change = _ => { };
        Text = text;
        change = quiet;
        if (property.Kind != MapObjectPropertyKind.Number)
            Problem = "";
    }

    private void SetTile(string x, string y)
    {
        (_x, _y) = (x, y);
        var isTile = TryRead(x, out var column) & TryRead(y, out var row);
        Problem = isTile ? "" : "Wpisz dwie liczby całkowite.";
        PropertyChanged?.Invoke(this, new(nameof(Problem)));
        if (isTile)
            change(property.CreateField(new MapTile(column, row)));
    }

    /// <summary>Wartość spoza obiektów gry też musi być na liście, bo inaczej pole wyglądałoby na puste.</summary>
    private void AddCurrent()
    {
        if (property.Kind is MapObjectPropertyKind.Choice or MapObjectPropertyKind.Example && _field is { } field && (field.Text.Length > 0 || field.Fields.Count > 0) && Selected is null)
            Options = [.. Options, new(field, field.Text.Length > 0 ? field.Text : "Zestaw z tego projektu", "")];
    }

    private string Describe(PropertyExample example) => property switch
    {
        { Kind: MapObjectPropertyKind.Example } => $"Jak w obiekcie {example.Source}",
        // Rodzaj sam niewiele mówi, więc obok jest nazwa obiektu, który tak działa.
        { Name: "Type" } => $"{example.Source} ({example.Value.Text})",
        _ => example.Value.Text,
    };

    private static bool TryRead(string text, out int number) => int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
}
