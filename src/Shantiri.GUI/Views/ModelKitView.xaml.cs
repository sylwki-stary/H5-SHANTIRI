using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Składa modele jednostek z części na ich oryginalnym szkielecie. Stan jest w <see cref="ModelKitModel"/>.</summary>
public partial class ModelKitView : UserControl, IResourceView, IStateView
{
    private const int SlotColors = 8;

    private Window? _window;

    public ModelKitView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var session = (CoreSession)DataContext;
            PanelSizes.Restore(session, ("modelkit.slots", SlotColumn), ("modelkit.details", DetailColumn));
            Designer.DataContext = new ModelKitModel(session, [.. Enumerable.Range(1, SlotColors).Select(number => FindColor($"PartColor{number}"))], FindColor("FrameBackground"), FindColor("Accent"));
            Model.Player.IsVisible = Model.Library.Player.IsVisible = IsVisible;
            LibraryShelf.For(session).Background = FindColor("FrameBackground");
            _ = new LibrarySelection(LibraryItems, Model.Library);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Designer.DataContext is ModelKitModel model)
                model.Player.IsVisible = model.Library.Player.IsVisible = IsVisible;
        };
        Loaded += (_, _) =>
        {
            _window?.Activated -= FollowFile;
            _window = Window.GetWindow(this);
            _window!.Activated += FollowFile;
        };
        Unloaded += (_, _) => _window?.Activated -= FollowFile;
    }

    private ModelKitModel Model => (ModelKitModel)Designer.DataContext;

    void IResourceView.Show(string path) => Model.Show(path);

    /// <summary>Otwiera zestaw i bierze do niego model z zasobów.</summary>
    internal void Use(KitFit fit, ResourceFile model) => Model.Use(fit, model);

    /// <summary>Otwiera zestaw i dodaje do niego elementy z biblioteki albo najpierw je przymierza.</summary>
    internal void Use(string folder, IReadOnlyList<LibrarySetItem> items, bool isTried) => Model.Use(folder, items, isTried);

    /// <summary>Zaczyna od modelu z zasobów nowy zestaw.</summary>
    internal void Create(ResourceFile model, string name, ModelCopy? copy) => Model.Create(model, name, copy);

    /// <summary>Czyta plik z nową częścią otwartego zestawu.</summary>
    public void Use(string path) => Model.Use(path);

    void IStateView.Save()
    {
        Model.EndStroke();
        PanelSizes.Save((CoreSession)DataContext, ("modelkit.slots", SlotColumn.ActualWidth), ("modelkit.details", DetailColumn.ActualWidth));
    }

    private Vector3 FindColor(string key)
    {
        var color = ((SolidColorBrush)FindResource(key)).Color;
        return new Vector3(color.R, color.G, color.B) / 255;
    }

    // Zestaw

    private void ShowStart(object sender, RoutedEventArgs e) => Model.ShowStart();

    private void CloseStart(object sender, RoutedEventArgs e) => Model.CloseStart();

    private void CreateKit(object sender, RoutedEventArgs e) => Model.Start.Create();

    private void CreateOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.Start.Create();
        e.Handled = true;
    }

    private void CreateClickedKit(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(UnitItems, (DependencyObject)e.OriginalSource) is not null)
            Model.Start.Create();
    }

    /// <summary>Przewija listę do pozycji, którą zaznaczył program.</summary>
    private void ShowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (UnitItems.SelectedItem is { } item)
            UnitItems.ScrollIntoView(item);
    }

    private void RemoveKit(object sender, RoutedEventArgs e)
    {
        if (Model.SelectedKit is { } kit
            && Ask($"Usunąć zestaw „{kit.Name}” razem z dodanymi do niego częściami i wariantami? Tego nie da się cofnąć. Wygląd zapisany już w modzie zostanie."))
            Model.Remove();
    }

    private void RemovePart(object sender, RoutedEventArgs e)
    {
        if (Ask($"Usunąć z zestawu część „{Model.PartName}”? Zniknie też z zapisanych wariantów. Tego nie da się cofnąć."))
            Model.RemovePart();
    }

    private bool Ask(string question) =>
        MessageBox.Show(Window.GetWindow(this)!, question, ProductInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    // Składanie

    private void Undo(object sender, RoutedEventArgs e) => Model.Undo();

    private void Redo(object sender, RoutedEventArgs e) => Model.Redo();

    private void Shuffle(object sender, RoutedEventArgs e) => Model.Shuffle();

    private void ShowOriginal(object sender, RoutedEventArgs e) => Model.ShowOriginal();

    private void ToggleClicked(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(TileItems, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: PartTile tile })
            Model.Toggle(tile);
    }

    private void ToggleWithKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Space or Key.Enter) || e.OriginalSource is not ListBoxItem { DataContext: PartTile tile })
            return;
        Model.Toggle(tile);
        e.Handled = true;
    }

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Restore(object sender, RoutedEventArgs e) => Model.Restore();

    private void SaveVariant(object sender, RoutedEventArgs e) => Model.SaveVariant();

    private void SaveVariantOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.SaveVariant();
        e.Handled = true;
    }

    private void ShowVariant(object sender, RoutedEventArgs e) => Model.ShowVariant((VariantRow)((FrameworkElement)sender).DataContext);

    private void RemoveVariant(object sender, RoutedEventArgs e) => Model.RemoveVariant((VariantRow)((FrameworkElement)sender).DataContext);

    // Podgląd

    private void Pick(ModelContent model, ModelHit hit) => Model.Pick(model, hit);

    private void DragPart(PlaceDrag drag) => Model.Drag(drag);

    private void ShowPlaced(object sender, RoutedEventArgs e) => Viewport.ShowPlaced();

    private void Snug(object sender, RoutedEventArgs e) => Model.Snug();

    private void MoveToBone(object sender, RoutedEventArgs e) => Model.MoveToBone();

    private void FitToBone(object sender, RoutedEventArgs e) => Model.IsPlacing = true;

    private void PinEffect(object sender, RoutedEventArgs e) => Model.PinEffectToBone();

    private void DyePart(object sender, RoutedEventArgs e) => Model.Dye(((SampleRow)((FrameworkElement)sender).DataContext).Color);

    private void ResetDyes(object sender, RoutedEventArgs e) => Model.ResetDyes();

    private void ClearPaint(object sender, RoutedEventArgs e) => Model.ClearPaint();

    private void ChoosePicture(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż obrazek do naklejenia", Filter = "Obraz|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" };
        if (dialog.ShowDialog(_window) == true)
            Model.AddPicture(dialog.FileName);
    }

    private void RemoveDecal(object sender, RoutedEventArgs e) => Model.RemoveDecal();

    private void RaiseDecal(object sender, RoutedEventArgs e) => Model.RaiseDecal();

    private void ResetPartShape(object sender, RoutedEventArgs e) => Model.ResetPartShape();

    private void RemoveMarked(object sender, RoutedEventArgs e) => Model.RemoveMarked();

    private void DetachMarked(object sender, RoutedEventArgs e) => Model.DetachMarked();

    private void ClearMarks(object sender, RoutedEventArgs e) => Model.ClearMarks();

    private void RestorePieces(object sender, RoutedEventArgs e) => Model.RestorePieces();

    private void UseFinish(object sender, RoutedEventArgs e) => Model.UseFinish((FinishRow)((FrameworkElement)sender).DataContext);

    private void ResetFinish(object sender, RoutedEventArgs e) => Model.ResetFinish();

    private void WriteTexture(object sender, RoutedEventArgs e) => Model.WriteTexture();

    private void ReadTexture(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż teksturę części", Filter = "Obraz|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff", InitialDirectory = Model.TextureFolder };
        if (dialog.ShowDialog(_window) == true)
            Model.ReadTexture(dialog.FileName);
    }

    private void ResetTexture(object sender, RoutedEventArgs e) => Model.ResetTexture();

    private void OpenTextureFolder(object sender, RoutedEventArgs e)
    {
        if (Model.TexturePath is { } path)
            Explore($"/select,\"{path}\"", path);
    }

    private void UseEffectWord(object sender, RoutedEventArgs e) => Model.UseWord((EffectWord)((FrameworkElement)sender).DataContext);

    private void SpreadEffect(object sender, RoutedEventArgs e) => Model.SpreadEffect();

    private void RemoveEffect(object sender, RoutedEventArgs e) => Model.RemoveEffect();

    private void SpreadSpeed(object sender, RoutedEventArgs e) => Model.SpreadSpeed();

    private void ResetMove(object sender, RoutedEventArgs e) => Model.ResetMove();

    private void ResetMoves(object sender, RoutedEventArgs e) => Model.ResetMoves();

    private void ChooseRecording(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż nagranie", Filter = "Nagranie|*.wav;*.ogg" };
        if (dialog.ShowDialog(_window) == true)
            Model.ReadRecording(dialog.FileName);
    }

    private void Silence(object sender, RoutedEventArgs e) => Model.Silence();

    private void ResetSound(object sender, RoutedEventArgs e) => Model.ResetSound();

    private void ResetSounds(object sender, RoutedEventArgs e) => Model.ResetSounds();

    private void ResetProportions(object sender, RoutedEventArgs e) => Model.ResetProportions();

    private void ShowHead(object sender, RoutedEventArgs e) => Model.ShowHead();

    private void ResetIcon(object sender, RoutedEventArgs e) => Model.ResetIcon();

    private void ToggleLock(object sender, RoutedEventArgs e) => Model.ToggleLock((SlotRow)((FrameworkElement)sender).DataContext);

    private void MirrorPart(object sender, RoutedEventArgs e) => Model.Copy(isMirrored: true);

    private void CopyPart(object sender, RoutedEventArgs e) => Model.Copy(isMirrored: false);

    private void FillEmpty(object sender, RoutedEventArgs e) => Model.FillEmpty();

    private void ResetPlace(object sender, RoutedEventArgs e) => Model.ResetPlace();

    private void UseOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty).UpdateSource();
        e.Handled = true;
    }

    private void EndStroke() => Model.EndStroke();

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void TogglePlaying(object sender, RoutedEventArgs e) => Model.Player.TogglePlaying();

    private void HoldTimeline(object sender, DragStartedEventArgs e) => Model.Player.IsHeld = true;

    private void ReleaseTimeline(object sender, DragCompletedEventArgs e) => Model.Player.IsHeld = false;

    // Przygotowanie części

    private void AddSlot(object sender, RoutedEventArgs e) => Model.AddSlot();

    private void RemoveSlot(object sender, RoutedEventArgs e) => Model.RemoveSlot();

    private void ProposeCut(object sender, RoutedEventArgs e) => Model.ProposeCut();

    private void GoToExport(object sender, RoutedEventArgs e) => Model.Page = KitPage.Export;

    private async void Export(object sender, RoutedEventArgs e) => await Model.Export();

    private void OpenExportFolder(object sender, RoutedEventArgs e)
    {
        if (Model.ExportPath is { } path)
            Explore($"/select,\"{path}\"", path);
    }

    private void OpenPartsFolder(object sender, RoutedEventArgs e)
    {
        if (Model.PartsFolder is { } path)
            Explore($"\"{path}\"", path);
    }

    private void Explore(string arguments, string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is Win32Exception or IOException)
        {
            MessageBox.Show(_window!, $"Nie otwarto folderu. Pliki są tutaj: {path}", ProductInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PickBone(int bone) => Model.PickBone(bone);

    private void ForgetBone(object sender, RoutedEventArgs e) => Model.ForgetBone();

    private void Attach(object sender, RoutedEventArgs e) => Model.Attach(brings: false);

    private void Bring(object sender, RoutedEventArgs e) => Model.Attach(brings: true);

    private void AddToBone(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż część dla tej kości", Filter = "Model z Blendera|*.glb" };
        if (dialog.ShowDialog(_window) == true)
            Model.AddToBone(dialog.FileName);
    }

    private void ShowBorrow(object sender, RoutedEventArgs e) => Model.ShowBorrow();

    private void CloseBorrow(object sender, RoutedEventArgs e) => Model.CloseBorrow();

    private void AddBorrowed(object sender, RoutedEventArgs e) => Model.AddBorrowed();

    private void ShowLibrary(object sender, RoutedEventArgs e) => Model.ShowLibrary();

    private void CloseLibrary(object sender, RoutedEventArgs e) => Model.CloseLibrary();

    private void SaveSet(object sender, RoutedEventArgs e) => Model.Library.SaveSet();

    private void SaveSetOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.Library.SaveSet();
        e.Handled = true;
    }

    private void SharePart(object sender, RoutedEventArgs e) => Model.SharePart();

    private void ShareLook(object sender, RoutedEventArgs e) => Model.ShareLook();

    private void AddFromLibrary(object sender, RoutedEventArgs e) => Model.AddFromLibrary();

    private void PlayTried(object sender, RoutedEventArgs e) => Model.Library.Player.TogglePlaying();

    private void ResetTryCamera(object sender, RoutedEventArgs e) => TryViewport.ResetCamera();

    private void UpdateParts(object sender, RoutedEventArgs e) => Model.UpdateParts(onlyShown: false);

    private void UpdateShownPart(object sender, RoutedEventArgs e) => Model.UpdateParts(onlyShown: true);

    private void OpenLibrary(object sender, RoutedEventArgs e) => ((MainWindow)_window!).Shell.Navigate(ViewIds.Library);

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż nowe części", Filter = "Modele z Blendera|*.glb", Multiselect = true };
        if (dialog.ShowDialog(_window) == true)
            Add(dialog.FileNames);
    }

    /// <summary>Dodaje do otwartego zestawu części z tych plików i folderów.</summary>
    public void Add(IReadOnlyList<string> paths) => Model.AddFiles(paths);

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż nową część", Filter = "Model z Blendera|*.glb" };
        if (dialog.ShowDialog(_window) == true)
            Use(dialog.FileName);
    }

    private void CheckDrop(object sender, DragEventArgs e)
    {
        e.Effects = (Model.IsReady || Model.IsLibrary) && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void UseDropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            if (Model.IsLibrary)
                _ = Model.Library.Shelf.Add(files);
            else if (Model.IsImport && files.Length == 1 && !Directory.Exists(files[0]))
                Use(files[0]);
            else
                Add(files);
        }
        e.Handled = true;
    }

    private void Add(object sender, RoutedEventArgs e) => Model.Add();

    /// <summary>Po powrocie z Blendera widać już zmieniony plik.</summary>
    private void FollowFile(object? sender, EventArgs e)
    {
        if (IsVisible)
            Model.FollowFile();
    }
}

/// <summary>Kolor tła z motywu, którego klucz podaje powiązanie.</summary>
public static class ThemeColor
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached("Key", typeof(string), typeof(ThemeColor), new(OnChanged));

    public static string? GetKey(Border border) => (string?)border.GetValue(KeyProperty);

    public static void SetKey(Border border, string? value) => border.SetValue(KeyProperty, value);

    private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is string key)
            ((Border)sender).SetResourceReference(Border.BackgroundProperty, key);
        else
            ((Border)sender).ClearValue(Border.BackgroundProperty);
    }
}
