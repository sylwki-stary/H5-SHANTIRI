using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Klocek na liście.</summary>
internal sealed record BlockRow(ResourceFile File)
{
    public string Name { get; } = File.ShortName;
    public string Icon => ResourceText.Icon(File.Kind);
    public string Info => $"{ResourceText.Kind(File.Kind)}, {File.Folder}";
    public string Path => File.Path;

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Lista klocków z gry: całe efekty i ich pojedyncze części.</summary>
/// <param name="only">Inny rodzaj obiektów, na przykład dźwięki. Lista ma wtedy tylko je.</param>
internal sealed class BlockPalette(string? only = null) : INotifyPropertyChanged
{
    // H5-Render: docs/engine/05-ndb-classes.md (SEffect, SParticleInstance, SLightInstance, SModelInstance)
    private static readonly Dictionary<string, string> Types = new()
    {
        ["Effect"] = "Efekty", ["ParticleInstance"] = "Cząsteczki", ["LightInstance"] = "Światła", ["ModelInstance"] = "Modele",
    };

    private BlockRow[] _all = [];

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<FilterOption> Kinds { get; } =
        [new("Wszystkie rodzaje", null), .. Types.Select(type => new FilterOption(type.Value, type.Key))];

    public IReadOnlyList<BlockRow> Rows { get; private set; } = [];

    /// <summary>Dlaczego lista jest pusta.</summary>
    public string EmptyText { get; private set; } = "";

    public string Text
    {
        get;
        set
        {
            field = value;
            Filter();
        }
    } = "";

    public FilterOption Kind
    {
        get => field ?? Kinds[0];
        set
        {
            field = value;
            Filter();
        }
    }

    public static bool IsBlock(ResourceFile file) => file.ObjectType is { } type && Types.ContainsKey(type);

    public void Show(IResourceLibrary? library)
    {
        _all = library is null ? [] : [.. library.Files.Where(file => only is null ? IsBlock(file) : file.ObjectType == only).Select(file => new BlockRow(file)).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)];
        EmptyText = library is { HasLinks: true } ? "Brak klocków o tej nazwie i rodzaju." : "Klocki pojawią się, gdy skończy się odczyt powiązań między plikami.";
        Filter();
    }

    private void Filter()
    {
        var words = Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Rows = [.. _all.Where(row => (Kind.Value is not string type || row.File.ObjectType == type)
            && words.All(word => row.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))];
        PropertyChanged?.Invoke(this, new(null));
    }
}
