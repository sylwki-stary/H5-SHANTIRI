using Shantiri.Core;

namespace Shantiri.Geometry;

public sealed class GeometryModule : IShantiriModule
{
    public string Name => "Geometry";
    public string Description => "Siatki i części modelu";
    public IReadOnlyList<string> ResearchChapters { get; } = ["06-geometry.md", "08-parts.md"];
}
