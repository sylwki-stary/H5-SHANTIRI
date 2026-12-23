using Shantiri.Core;

namespace Shantiri.Resources;

public sealed class ResourcesModule : IShantiriModule
{
    public string Name => "Resources";
    public string Description => "Baza zasobów: XDB i pliki binarne";
    public IReadOnlyList<string> ResearchChapters { get; } = ["03-database.md", "04-serializer.md", "05-ndb-classes.md"];
}
