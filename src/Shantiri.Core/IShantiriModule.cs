namespace Shantiri.Core;

/// <summary>Wyspecjalizowana część programu. Moduły zna tylko Host, a łączą je kontrakty z Core.</summary>
public interface IShantiriModule
{
    string Name { get; }
    string Description { get; }

    /// <summary>Rozdziały z docs/engine w H5-Render, na których opiera się moduł.</summary>
    IReadOnlyList<string> ResearchChapters { get; }
}
