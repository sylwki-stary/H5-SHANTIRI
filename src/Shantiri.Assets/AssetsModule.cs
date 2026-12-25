using Shantiri.Core;

namespace Shantiri.Assets;

public sealed class AssetsModule : IShantiriModule
{
    public string Name => "Assets";
    public string Description => "Pliki gry, mody i odczyt zasobów";
    public IReadOnlyList<string> ResearchChapters { get; } =
    [
        "02-files.md", "03-database.md", "04-serializer.md", "05-ndb-classes.md", "06-geometry.md",
    ];
    public IReadOnlyList<ModuleFeature> Features { get; } =
    [
        new("Przeglądanie archiwów i modów", "3a", IsReady: true),
        new("Powiązania między plikami", "3b", IsReady: true),
        new("Tekstury i dane modeli", "3c", IsReady: true),
        new("Składanie obiektów i zapis moda", "5"),
        new("Projektant obiektów mapy", "12", IsReady: true),
        new("Projektant modeli: części jednostek", "13", IsReady: true),
        new("Wymiana modeli z Blenderem i innymi edytorami", "11", IsReady: true),
    ];
}
