using Shantiri.Core;

namespace Shantiri.Materials;

public sealed class MaterialsModule : IShantiriModule
{
    public string Name => "Materials";
    public string Description => "Materiały i tekstury";
    public IReadOnlyList<string> ResearchChapters { get; } = ["09-materials.md"];
}
