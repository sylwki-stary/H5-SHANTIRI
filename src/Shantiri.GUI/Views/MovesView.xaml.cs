using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmienia ruchy jednostki i zapisuje je w modzie. Stan jest w <see cref="MovesModel"/>.</summary>
public partial class MovesView : UserControl, IResourceView, IPlaceView
{
    public MovesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Designer.DataContext = new MovesModel(Session);
            Model.Player.IsVisible = IsVisible;
            Model.ProjectsChanged += ShowTabs;
            Model.Leaving += () => Leaving?.Invoke();
            Model.Moved += () => Moved?.Invoke();
            ShowTabs();
        };
        ProjectTabs.Chosen += id => Model.Go(id);
        ProjectTabs.Closed += id => Model.Close(id);
        IsVisibleChanged += (_, _) =>
        {
            if (Designer.DataContext is not MovesModel model)
                return;
            model.Player.IsVisible = IsVisible;
            if (!IsVisible)
                model.Settle();
        };
        Timeline.MarkerMoved += (index, time) => Model.MoveMarker(index, time);
        Timeline.PoseMoved += (index, time) => Model.ShiftPose(index, time);
        Timeline.PoseRemoved += () => Model.RemovePose();
        Timeline.Held += isHeld =>
        {
            Model.Player.IsHeld = isHeld;
            if (!isHeld)
                Model.EndEdit();
        };
    }

    private MovesModel Model => (MovesModel)Designer.DataContext;

    private CoreSession Session => (CoreSession)DataContext;

    public event Action? Leaving;
    public event Action? Moved;

    // Pusty tekst to ekran startowy, bo null znaczyłby, że widok nie ma miejsca do zapamiętania.
    object IPlaceView.Place => Session.Moves.CurrentId ?? "";

    void IPlaceView.Restore(object place) => Model.Go((string)place is { Length: > 0 } id ? id : null);

    void IResourceView.Show(string path) => Model.Open(path);

    private void ShowTabs() => ProjectTabs.Show(Session.Moves.Open.Select(project => new ProjectTab(project.Id, project.Name, "IconAnimation", project.IsChanged)), Session.Moves.CurrentId);

    /// <summary>Klawisze zakładek. Woła je okno.</summary>
    internal void HandleKeys(KeyEventArgs e) => ProjectTabs.HandleKeys(e);

    private void OpenBattle(object sender, RoutedEventArgs e)
    {
        Model.Settle();
        if (Session.Moves.Find(Session.Moves.CurrentId) is { } project)
            ((MainWindow)Window.GetWindow(this)!).Shell.Show<BattleView>(ViewIds.Battle, view => view.Show(project.Edits.Path, project.Id));
    }

    private void CreateProject(object sender, RoutedEventArgs e) => Model.Start.Create();

    private void CreateOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.Start.Create();
        e.Handled = true;
    }

    private void CreateClicked(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            Model.Start.Create();
    }

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        if (Model.Start.Selected is { } row)
            Model.Go(row.Id);
    }

    private void OpenClicked(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            OpenProject(sender, e);
    }

    private void CopyProject(object sender, RoutedEventArgs e)
    {
        if (Model.Start.Selected is { } row)
            Model.Copy(row.Id);
    }

    private void RemoveProject(object sender, RoutedEventArgs e)
    {
        if (Model.Start.Selected is { } row
            && MessageBox.Show(Window.GetWindow(this)!, $"Usunąć projekt „{row.Name}” razem ze zmianami, których nie ma w modzie? Tego nie da się cofnąć. Ruchy zapisane już w modzie zostaną.",
                ProductInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.Remove(row.Id);
    }

    private static bool IsOnItem(object list, MouseButtonEventArgs e) =>
        e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement((ItemsControl)list, (DependencyObject)e.OriginalSource) is not null;

    private void ShowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void PickBone(int bone) => Model.PickBone(bone);

    private void DragBone(PlaceDrag drag) => Model.DragBone(drag);

    private void EndBoneDrag() => Model.EndBoneDrag();

    private void AddPose(object sender, RoutedEventArgs e) => Model.AddPose();

    private void CopyPose(object sender, RoutedEventArgs e) => Model.CopyPose();

    private void PastePose(object sender, RoutedEventArgs e) => Model.PastePose();

    private void RemovePose(object sender, RoutedEventArgs e) => Model.RemovePose();

    private void ResetBone(object sender, RoutedEventArgs e) => Model.ResetBone();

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

    private void AddDonor(object sender, RoutedEventArgs e) => Model.AddDonor();

    private void AddDonorClicked(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(sender, e))
            Model.AddDonor();
    }

    private void RemoveDonor(object sender, RoutedEventArgs e) => Model.RemoveDonor((DonorRow)((FrameworkElement)sender).DataContext);

    // Kółko nad zwiniętą listą ma przewijać panel, a nie po cichu zmieniać wybór.
    private void ScrollPage(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen)
            return;
        Page.ScrollToVerticalOffset(Page.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void RemoveJoined(object sender, RoutedEventArgs e) => Model.RemoveJoined((JoinedRow)((FrameworkElement)sender).DataContext);

    private void AddMove(object sender, RoutedEventArgs e) => Model.AddMove();

    private void AddMoveOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.AddMove();
        e.Handled = true;
    }

    private void RemoveMove(object sender, RoutedEventArgs e) => Model.RemoveMove();

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void ResetMove(object sender, RoutedEventArgs e) => Model.Reset();

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Restore(object sender, RoutedEventArgs e) => Model.Restore();
}
