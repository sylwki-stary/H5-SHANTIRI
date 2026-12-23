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
}
