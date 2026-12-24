using Shantiri.Core;

namespace Shantiri.Render;

public sealed class RenderModule : IShantiriModule
{
    public string Name => "Render";
    public string Description => "Scena, rysowanie obrazu i dźwięk";
    public IReadOnlyList<string> ResearchChapters { get; } =
    [
        "08-parts.md", "09-materials.md", "10-device.md", "11-scene.md", "12-light.md",
        "13-effects.md", "14-terrain.md", "15-frame.md", "16-camera.md",
    ];
    public IReadOnlyList<ModuleFeature> Features { get; } =
    [
        new("Podgląd 3D", "4a", IsReady: true),
        new("Efekty w podglądzie", "4c", IsReady: true),
        new("Cienie, lustra, woda i niebo", "4d", IsReady: true),
        new("Dźwięki", "8", IsReady: true),
        new("Wskazywanie obiektów sceny", "9", IsReady: true),
    ];
}
