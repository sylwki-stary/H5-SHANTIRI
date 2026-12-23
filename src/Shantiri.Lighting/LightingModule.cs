using Shantiri.Core;

namespace Shantiri.Lighting;

public sealed class LightingModule : IShantiriModule
{
    public string Name => "Lighting";
    public string Description => "Światło i cienie";
    public IReadOnlyList<string> ResearchChapters { get; } = ["12-light.md"];
}
