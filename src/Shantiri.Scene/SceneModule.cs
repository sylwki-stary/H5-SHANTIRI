using Shantiri.Core;

namespace Shantiri.Scene;

public sealed class SceneModule : IShantiriModule
{
    public string Name => "Scene";
    public string Description => "Scena, kamera i widoczne części";
    public IReadOnlyList<string> ResearchChapters { get; } = ["11-scene.md", "16-camera.md"];
}
