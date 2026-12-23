namespace Shantiri.Core;

/// <summary>Wyspecjalizowana część programu. Moduły zna tylko Host, a łączą je kontrakty z Core.</summary>
public interface IShantiriModule
{
    string Name { get; }
    string Description { get; }

    /// <summary>Rozdziały z docs/engine w H5-Render, na których opiera się moduł.</summary>
    IReadOnlyList<string> ResearchChapters { get; }

    /// <summary>Funkcje dla użytkownika, także planowane. Ekran startowy pokazuje, które już działają.</summary>
    IReadOnlyList<ModuleFeature> Features { get; }
}

/// <param name="Stage">Etap z docs/PLAN.md, w którym funkcja powstaje.</param>
/// <param name="IsReady">Ustaw na true dopiero wtedy, gdy funkcja działa w programie.</param>
public sealed record ModuleFeature(string Name, string Stage, bool IsReady = false);
