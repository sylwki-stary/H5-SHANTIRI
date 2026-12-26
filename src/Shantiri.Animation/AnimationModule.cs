using Shantiri.Core;

namespace Shantiri.Animation;

public sealed class AnimationModule : IShantiriModule
{
    public string Name => "Animation";
    public string Description => "Szkielety i animacje";
    public IReadOnlyList<string> ResearchChapters { get; } =
    [
        "07-animation.md", "13-effects.md",
    ];
    public IReadOnlyList<ModuleFeature> Features { get; } =
    [
        new("Odtwarzanie animacji", "4b", IsReady: true),
        new("Cząsteczki i światła efektów", "4c", IsReady: true),
        new("Smugi za bronią", "4d", IsReady: true),
        new("Zmiana ruchu", "15a", IsReady: true),
    ];
}
