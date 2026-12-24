using System.Windows;
using System.Windows.Controls;

namespace Shantiri.GUI.Views;

/// <summary>Odsłuch dźwięku. Stan jest w <see cref="SoundPreview"/>. Po zniknięciu z ekranu dźwięk milknie.</summary>
public partial class SoundPanel : UserControl
{
    public SoundPanel()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                (DataContext as SoundPreview)?.Stop();
        };
    }

    private void TogglePlaying(object sender, RoutedEventArgs e) => ((SoundPreview)DataContext).TogglePlaying();
}
