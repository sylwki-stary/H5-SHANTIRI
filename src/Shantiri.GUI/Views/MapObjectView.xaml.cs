using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Składa własny obiekt mapy z szablonu i klocków. Stan jest w <see cref="MapObjectModel"/>.</summary>
public partial class MapObjectView : UserControl, IResourceView, IStateView
{
    public MapObjectView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var session = (CoreSession)DataContext;
            PanelSizes.Restore(session, ("mapobject.templates", TemplatesColumn), ("mapobject.block", BlockColumn));
            Designer.DataContext = new MapObjectModel(session) { FindColor = FindColor };
            Model.Player.IsVisible = IsVisible;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Designer.DataContext is MapObjectModel model)
                model.Player.IsVisible = IsVisible;
        };
    }

    private MapObjectModel Model => (MapObjectModel)Designer.DataContext;

    void IResourceView.Show(string path) => Model.Show(path);

    void IStateView.Save() => PanelSizes.Save((CoreSession)DataContext, ("mapobject.templates", TemplatesColumn.ActualWidth), ("mapobject.block", BlockColumn.ActualWidth));

    // Te same kolory ma plansza, więc pole łatwo znaleźć w podglądzie.
    private Vector3 FindColor(TileColor kind)
    {
        var color = ((SolidColorBrush)FindResource(kind switch { TileColor.Blocked => "TileBlocked", TileColor.Entry => "TileEntry", _ => "TileHole" })).Color;
        return new Vector3(color.R, color.G, color.B) / 255;
    }

    /// <summary>Przewija listę do pozycji, którą zaznaczył program.</summary>
    private void ShowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void Redo(object sender, RoutedEventArgs e) => Model.Redo();

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Fit(object sender, RoutedEventArgs e) => Model.Fit();

    private void RemoveBlock(object sender, RoutedEventArgs e) => Model.RemoveBlock();

    private void TakeTiles(object sender, RoutedEventArgs e) => Model.TakeTiles();

    private void PressTile(object sender, RoutedEventArgs e) => Model.Press(((TileCell)((FrameworkElement)sender).DataContext).Tile);

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;
}
