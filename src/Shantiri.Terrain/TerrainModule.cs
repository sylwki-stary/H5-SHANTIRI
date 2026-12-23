using Shantiri.Core;

namespace Shantiri.Terrain;

public sealed class TerrainModule : IShantiriModule
{
    public string Name => "Terrain";
    public string Description => "Teren, skały i woda";
    public IReadOnlyList<string> ResearchChapters { get; } = ["14-terrain.md"];
}
