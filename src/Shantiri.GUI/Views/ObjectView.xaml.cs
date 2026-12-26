using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Obiekt z części: drzewo powiązań i pola zaznaczonej części. Stan jest w <see cref="ObjectModel"/>.</summary>
public partial class ObjectView : UserControl
{
    public ObjectView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Editor.DataContext = new ObjectModel((CoreSession)DataContext);
            Model.Player.Scene.FindCamera = () => Viewport.Camera;
            Model.IsActive = IsVisible;
            Model.Player.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is null) // Nowy model, a nie kolejna klatka animacji.
                    ShowPanels();
            };
            Model.Exchange.PropertyChanged += (_, _) =>
            {
                // Zakładka właśnie zniknęła, a jej treść by została.
                if (!Model.Exchange.IsAvailable && ExchangeTab.IsSelected)
                    DetailsPanel.SelectedIndex = 0;
            };
            ShowPanels();
        };
        Viewport.Picked += source => Model.Choose(source);
        IsVisibleChanged += (_, _) =>
        {
            if (Editor.DataContext is not ObjectModel model)
                return;
            model.IsActive = IsVisible;
            // Rozdzielacze mogły się przesunąć w innej karcie.
            if (IsVisible)
                PanelSizes.Restore(Session, [.. Panels]);
        };
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (e.OriginalSource is GridSplitter)
                SaveLayout();
        }), handledEventsToo: true);
    }

    private ObjectModel Model => (ObjectModel)Editor.DataContext;
    private ShellModel Shell => ((MainWindow)Window.GetWindow(this)!).Shell;

    private CoreSession Session => (CoreSession)DataContext;

    private (string Key, DefinitionBase Panel)[] Panels => [("object.parts", PartsColumn), ("object.details", DetailsColumn), ("object.player", PlayerRow)];

    internal void Show(string path) => Model.Open(path);

    /// <summary>Zwalnia model i zatrzymuje dźwięk.</summary>
    internal void Close() => Model.Open(null);

    // Bez tego klawisze trafiałyby dalej do widoku, z którego otwarto plik.
    internal void FocusParts() => Dispatcher.InvokeAsync(() => Parts.Focus(), DispatcherPriority.Input);

    internal void SaveLayout() => PanelSizes.Save(Session, Panels.Select(panel => (panel.Key, panel.Panel switch
    {
        ColumnDefinition column => column.ActualWidth,
        RowDefinition row => row.ActualHeight,
        _ => 0,
    })));

    private void OpenViewMenu(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        (button.ContextMenu.PlacementTarget, button.ContextMenu.Placement, button.ContextMenu.IsOpen) = (button, PlacementMode.Top, true);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var isLarge = Enlarger.IsChecked == true;
        if (e.Key == Key.F11 && (isLarge || Model.HasModel) || e.Key == Key.Escape && isLarge)
        {
            Enlarger.IsChecked = !isLarge;
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private void ResizePreview(object sender, RoutedEventArgs e)
    {
        ShowPanels();
        Viewport.Focus(); // Klawisze mogły należeć do panelu, którego już nie widać.
    }

    /// <summary>
    /// W dużym podglądzie nie ma innych paneli, a panel animacji znika też wtedy, gdy nie ma czego odtwarzać.
    /// Panele tylko się chowają, więc po powrocie mają te same wielkości.
    /// </summary>
    private void ShowPanels()
    {
        var isLarge = Enlarger.IsChecked == true;
        var hasPlayer = !isLarge && (Model.Player.HasChoices || Model.Player.EmptyText.Length > 0);
        foreach (var panel in new UIElement[] { PartsPanel, LeftSplitter, RightSplitter, DetailsPanel })
            panel.Visibility = isLarge ? Visibility.Collapsed : Visibility.Visible;
        MiddleSplitter.Visibility = PlayerPanel.Visibility = hasPlayer ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(Middle, isLarge ? 0 : 2);
        Grid.SetColumnSpan(Middle, isLarge ? 5 : 1);
        Grid.SetRowSpan(Preview, hasPlayer ? 1 : 3);
    }

    private void CheckDrop(object sender, DragEventArgs e) => ExchangePanel.CheckDrop(Model.Exchange, e);

    private void UseDropped(object sender, DragEventArgs e)
    {
        if (ExchangePanel.UseDropped(Model.Exchange, e))
            ExchangeTab.IsSelected = true;
    }

    private void SelectPart(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is PartNode node)
            Model.Select(node);
    }

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void ShowSelectedAnimation(object sender, SelectionChangedEventArgs e)
    {
        if (Animations.SelectedItem is { } animation)
            Animations.ScrollIntoView(animation);
    }

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;

    private void OpenEffect(object sender, RoutedEventArgs e) 
    {
        if (Model.Player.Effect is { } path)
            Shell.Open(path);
    }

    private void OpenChosen(object sender, RoutedEventArgs e)
    {
        if (Model.Chosen?.Path is { } path)
            Shell.Open(path);
    }

    private void ShowChosenInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Chosen?.Path is { } path)
            Shell.Show(ViewIds.Assets, path);
    }

    private void OpenField(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is FieldRow { Target: { } file })
            Shell.Open(file.Path);
    }

    private void CopyFields(object sender, RoutedEventArgs e) => CopyFields(row => $"{row.Name}\t{TextOf(row)}");

    private void CopyValues(object sender, RoutedEventArgs e) => CopyFields(TextOf);

    private static string TextOf(FieldRow row) => row.Note.Length == 0 ? row.Value : $"{row.Value} {row.Note}";

    /// <summary>Kopiuje zaznaczone wiersze w takiej kolejności, w jakiej je widać.</summary>
    private void CopyFields(Func<FieldRow, string> format)
    {
        var chosen = Fields.SelectedItems.Cast<FieldRow>().ToHashSet(ReferenceEqualityComparer.Instance);
        if (chosen.Count > 0)
            ClipboardText.Copy(this, string.Join(Environment.NewLine, Model.Fields.Where(chosen.Contains).Select(format)));
    }

    private void HandleFieldKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control)
            return;
        CopyFields(sender, e);
        e.Handled = true;
    }

    private void CopyPath(object sender, RoutedEventArgs e)
    {
        if (Model.Details is { } details)
            ClipboardText.Copy(this, details.Path);
    }

    private void CloseChosen(object sender, RoutedEventArgs e) => Model.Choose(null);

    private void OpenAssets(object sender, RoutedEventArgs e) => Shell.Navigate(ViewIds.Assets);

    private void OpenDesigner(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.Designer, Model.Roots[0].Path);

    private void OpenMoves(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.Moves, Model.Roots[0].Path);

    private void UseAsTemplate(object sender, RoutedEventArgs e) => Shell.Show(ViewIds.MapObject, Model.Roots[0].Path);

    private void ShowInAssets(object sender, RoutedEventArgs e)
    {
        if (Model.Details is { } details)
            Shell.Show(ViewIds.Assets, details.Path);
    }
}
