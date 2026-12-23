using Shantiri.Core;

namespace Shantiri.Effects;

public sealed class EffectsModule : IShantiriModule
{
    public string Name => "Effects";
    public string Description => "Efekty i cząsteczki";
    public IReadOnlyList<string> ResearchChapters { get; } = ["13-effects.md"];
}
