using System.Windows;
using System.Windows.Media;
using Shantiri.Themes;

namespace Shantiri.GUI;

/// <summary>Wzornik motywu. Służy do oceny wyglądu i do testu startu, który dzięki niemu wczytuje każdy styl.</summary>
public partial class ThemeSamplesWindow : Window
{
    public ThemeSamplesWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => TitleBar.UseDark(this);
        Table.ItemsSource = Enumerable.Range(1, 200)
            .Select(number => new { Name = $"Przyklad{number:000}.xdb", Kind = number % 3 == 0 ? "Tekstura" : "Model", Size = $"{number * 3} KB" })
            .ToArray();
        Colors.ItemsSource = Theme.Entries<SolidColorBrush>();
        Icons.ItemsSource = Theme.Entries<Geometry>();
    }
}
