using System.Windows;
using System.Windows.Controls;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Pamięta wielkości paneli, które użytkownik ustawił rozdzielaczem.</summary>
internal static class PanelSizes
{
    /// <summary>Przywraca zapisane wielkości. Panel, którego nikt nie zmieniał, zostaje przy wielkości z XAML.</summary>
    public static void Restore(CoreSession session, params (string Key, DefinitionBase Panel)[] panels)
    {
        foreach (var (key, panel) in panels)
        {
            if (!session.Workspace.Sizes.TryGetValue(key, out var size) || !double.IsFinite(size) || size <= 0)
                continue;
            if (panel is ColumnDefinition column)
                column.Width = new(Math.Max(size, column.MinWidth));
            else if (panel is RowDefinition row)
                row.Height = new(Math.Max(size, row.MinHeight));
        }
    }

    public static void Save(CoreSession session, params IEnumerable<(string Key, double Size)> sizes)
    {
        var all = new Dictionary<string, double>(session.Workspace.Sizes);
        // Widok, którego jeszcze nie ułożono, nie ma wielkości.
        foreach (var (key, size) in sizes)
            if (size > 0)
                all[key] = Math.Round(size);
        if (all.Count != session.Workspace.Sizes.Count || all.Any(entry => session.Workspace.Sizes[entry.Key] != entry.Value))
            session.Workspace = session.Workspace with { Sizes = all };
    }
}
