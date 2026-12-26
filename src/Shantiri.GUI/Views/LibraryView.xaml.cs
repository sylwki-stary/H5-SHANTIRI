using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Biblioteka części: pliki .glb wspólne dla wszystkich zestawów. Stan jest w <see cref="LibraryModel"/>.</summary>
public partial class LibraryView : UserControl, IStateView
{
    public LibraryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var session = (CoreSession)DataContext;
            PanelSizes.Restore(session, ("library.details", DetailColumn));
            var color = ((SolidColorBrush)FindResource("FrameBackground")).Color;
            LibraryShelf.For(session).Background = new Vector3(color.R, color.G, color.B) / 255;
            var model = new LibraryModel(session);
            Catalog.DataContext = model;
            _ = new LibrarySelection(ItemList, model);
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || Catalog.DataContext is not LibraryModel model)
                return;
            model.Shelf.Load();
            model.ReadKits();
        };
    }

    private LibraryModel Model => (LibraryModel)Catalog.DataContext;

    void IStateView.Save() => PanelSizes.Save((CoreSession)DataContext, ("library.details", DetailColumn.ActualWidth));

    /// <summary>Kopiuje do biblioteki te pliki i foldery.</summary>
    public void Add(IReadOnlyList<string> paths) => Model.Add(paths);

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż pliki do biblioteki", Filter = "Modele glTF i paczki|*.glb;*.biblioteka", Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Add(dialog.FileNames);
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Wskaż folder z plikami .glb" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Add([dialog.FolderName]);
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        var path = Model.Shelf.Folder;
        try
        {
            Directory.CreateDirectory(path);
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is Win32Exception or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Nie otwarto folderu. Pliki są tutaj: {path}", ProductInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CheckDrop(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void UseDropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            Add(files);
        e.Handled = true;
    }

    private void ClearFilters(object sender, RoutedEventArgs e) => Model.ShowAll();

    private void SaveSet(object sender, RoutedEventArgs e) => Model.SaveSet();

    private void SaveSetOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        Model.SaveSet();
        e.Handled = true;
    }

    private void RenameSet(object sender, RoutedEventArgs e) => Model.RenameSet();

    private void RemoveSet(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"Usunąć komplet „{Model.Set.Name}”? Jego elementy zostaną w bibliotece.", ProductInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.RemoveSet();
    }

    private void WritePack(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Zapisz zaznaczone elementy w paczce", Filter = "Paczka biblioteki|*.biblioteka", FileName = Model.PackName };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Model.WritePack(dialog.FileName);
    }

    /// <summary>Zapisuje zaznaczone elementy w tym pliku.</summary>
    public void WritePack(string path) => Model.WritePack(path);

    private void FindUnits(object sender, RoutedEventArgs e) => Model.FindUnits();

    private void UseInKit(object sender, RoutedEventArgs e) => Use(isTried: false);

    private void TryInKit(object sender, RoutedEventArgs e) => Use(isTried: true);

    private void Use(bool isTried)
    {
        if (Model is not { CanUse: true, SelectedKit: { } kit })
            return;
        var items = Model.SetItems;
        ((MainWindow)Window.GetWindow(this)!).Shell.Show<ModelKitView>(ViewIds.ModelKit, view => view.Use(kit.Folder, items, isTried));
    }

    private void ReplaceFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = $"Wskaż nową wersję: {Model.Title}", Filter = "Modele glTF|*.glb" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Replace(dialog.FileName);
    }

    /// <summary>Zastępuje tym plikiem zaznaczony element.</summary>
    public void Replace(string path) => Model.Replace(path);

    private void RemoveItems(object sender, RoutedEventArgs e) => Remove();

    private void RemoveWithKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || !Model.HasSelected)
            return;
        Remove();
        e.Handled = true;
    }

    private void Remove()
    {
        if (MessageBox.Show(Window.GetWindow(this)!, $"{Model.RemoveQuestion} Zestawy, które z niego korzystają, mają własne kopie, więc nic w nich nie zniknie.", ProductInfo.Name,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            Model.Remove();
    }

    private void UseOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty).UpdateSource();
        e.Handled = true;
    }

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();
}
