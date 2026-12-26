using System.Windows;
using System.Windows.Controls;

namespace Shantiri.GUI.Views;

/// <summary>Podstawowe opcje podglądu 3D. Ten sam pasek leży w rogu każdego podglądu.</summary>
public partial class PreviewBar : UserControl
{
    public static readonly DependencyProperty ViewportProperty = DependencyProperty.Register(nameof(Viewport), typeof(ModelViewport), typeof(PreviewBar));

    public PreviewBar() => InitializeComponent();

    public ModelViewport? Viewport { get => (ModelViewport?)GetValue(ViewportProperty); set => SetValue(ViewportProperty, value); }

    private void LookFromFront(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Front);

    private void LookFromSide(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Side);

    private void LookFromTop(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Top);
}
