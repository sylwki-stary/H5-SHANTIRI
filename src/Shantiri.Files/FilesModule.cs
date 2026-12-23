using Shantiri.Core;

namespace Shantiri.Files;

public sealed class FilesModule : IShantiriModule
{
    public string Name => "Files";
    public string Description => "Archiwa gry, mody i strumienie";
    public IReadOnlyList<string> ResearchChapters { get; } = ["02-files.md"];
}
