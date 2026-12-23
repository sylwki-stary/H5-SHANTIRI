using System.Windows;
using Shantiri.Core;

namespace Shantiri.GUI;

public partial class MainWindow : Window
{
    public MainWindow(CoreSession session)
    {
        InitializeComponent();
        DataContext = session;
        Title = $"{ProductInfo.Name} {ProductInfo.Version}";
    }
}
