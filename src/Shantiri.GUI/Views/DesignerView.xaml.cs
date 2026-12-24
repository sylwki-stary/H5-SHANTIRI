using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Składa obiekt z klocków gry. Stan jest w <see cref="DesignerModel"/>.</summary>
public partial class DesignerView : UserControl, IResourceView
{
    public DesignerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Designer.DataContext = new DesignerModel((CoreSession)DataContext);
            Model.Player.IsVisible = IsVisible;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Designer.DataContext is DesignerModel model)
                model.Player.IsVisible = IsVisible;
        };
    }

    private DesignerModel Model => (DesignerModel)Designer.DataContext;

    void IResourceView.Show(string path) => Model.Show(path);

    private static T DataOf<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    private void AddBlock(object sender, RoutedEventArgs e) => Model.Add(DataOf<BlockRow>(sender).File);

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void MergeMarked(object sender, RoutedEventArgs e) => Model.MergeMarked();

    private void MergeConflict(object sender, RoutedEventArgs e) => Model.MergeClip(DataOf<ProblemRow>(sender).Conflict!.Value);

    private void RemoveEffect(object sender, RoutedEventArgs e) => Model.Remove(DataOf<EffectNode>(sender).Id);

    private void AddToAllClips(object sender, RoutedEventArgs e) => Model.AddToAllClips(DataOf<EffectNode>(sender).Id);

    private void RemovePart(object sender, RoutedEventArgs e) => Model.RemoveSelectedPart();

    private void SelectNode(object sender, RoutedPropertyChangedEventArgs<object> e) => Model.Select(e.NewValue);

    private void StepNumber(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down))
            return;
        DataOf<NumberField>(sender).Step((e.Key == Key.Up ? 1 : -1) * (Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1));
        e.Handled = true;
    }

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;

    private void OpenAssets(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)!).Shell.Navigate(ViewIds.Assets);
}
