using System.Windows;
using Shantiri.Engine;

namespace Shantiri.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = $"{ProductInfo.Name} {ProductInfo.Version}";
    }
}
