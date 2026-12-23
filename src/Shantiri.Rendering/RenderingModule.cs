using Shantiri.Core;

namespace Shantiri.Rendering;

public sealed class RenderingModule : IShantiriModule
{
    public string Name => "Rendering";
    public string Description => "Karta graficzna i rysowanie klatki";
    public IReadOnlyList<string> ResearchChapters { get; } = ["10-device.md", "15-frame.md"];
}
