using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmienia ruchy jednostki i zapisuje je w modzie. Stan jest w <see cref="MovesModel"/>.</summary>
public partial class MovesView : UserControl, IResourceView
{
    public MovesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Editor.DataContext = new MovesModel((CoreSession)DataContext);
            Model.Player.IsVisible = IsVisible;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Editor.DataContext is not MovesModel model)
                return;
            model.Player.IsVisible = IsVisible;
            if (!IsVisible)
                model.Settle();
        };
        Timeline.MarkerMoved += (index, time) => Model.MoveMarker(index, time);
        Timeline.Held += isHeld =>
        {
            Model.Player.IsHeld = isHeld;
            if (!isHeld)
                Model.EndEdit();
        };
    }

    private MovesModel Model => (MovesModel)Editor.DataContext;

    void IResourceView.Show(string path)
    {
        Model.Text = "";
        Model.Open(path);
    }

    private void ShowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void EndSliding(object sender, DragCompletedEventArgs e) => Model.EndEdit();

    private void UseOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty).UpdateSource();
        e.Handled = true;
    }

    /// <summary>Wybór z listy od razu dołącza ruch, a pole wraca do pustego, żeby ten sam dało się wybrać jeszcze raz.</summary>
    private void Join(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: MoveRow row } box)
            return;
        box.SelectedItem = null;
        Model.Join(row);
    }

    // Kółko nad zwiniętą listą ma przewijać panel, a nie po cichu zmieniać wybór.
    private void ScrollPage(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen)
            return;
        Page.ScrollToVerticalOffset(Page.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void RemoveJoined(object sender, RoutedEventArgs e) => Model.RemoveJoined((JoinedRow)((FrameworkElement)sender).DataContext);

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void ResetMove(object sender, RoutedEventArgs e) => Model.Reset();

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Restore(object sender, RoutedEventArgs e) => Model.Restore();
}
