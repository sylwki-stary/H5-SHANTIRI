using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Shantiri.GUI.Views;

/// <summary>Panel „Wymiana”. Stan jest w <see cref="ExchangeModel"/>.</summary>
public partial class ExchangePanel : UserControl
{
    public ExchangePanel() => InitializeComponent();

    private ExchangeModel Model => (ExchangeModel)DataContext;

    /// <summary>Pokazuje model ze wskazanego pliku .glb.</summary>
    public void Use(string path) => Model.Use(path);

    /// <summary>Plik .glb upuszczony na podgląd albo na ten panel.</summary>
    internal static void CheckDrop(ExchangeModel model, DragEventArgs e)
    {
        e.Effects = model.IsAvailable && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <returns>Fałsz, gdy upuszczono coś innego niż plik.</returns>
    internal static bool UseDropped(ExchangeModel model, DragEventArgs e)
    {
        if (!model.IsAvailable || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
            return false;
        e.Handled = true;
        model.Use(files[0]);
        return true;
    }

    private void CheckDrop(object sender, DragEventArgs e) => CheckDrop(Model, e);

    private void UseDropped(object sender, DragEventArgs e) => UseDropped(Model, e);

    // Listy w panelu są pokazane w całości, więc kółko ma przewijać panel, a nie zatrzymywać się na liście.
    private void ScrollPage(object sender, MouseWheelEventArgs e)
    {
        Page.ScrollToVerticalOffset(Page.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void Export(object sender, RoutedEventArgs e) => Model.Export();

    private void OpenFolder(object sender, RoutedEventArgs e) => Model.OpenFolder();

    private void ChooseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Wskaż model", Filter = "Modele glTF (*.glb)|*.glb" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            Use(dialog.FileName);
    }

    private void Save(object sender, RoutedEventArgs e) => Model.Save();

    private void Restore(object sender, RoutedEventArgs e) => Model.Restore();

    private void OpenNewObject(object sender, RoutedEventArgs e)
    {
        if (Model.NewObject is { } path)
            ((MainWindow)Window.GetWindow(this)!).Shell.Open(path);
    }
}
