using System.Windows;
using System.Windows.Controls;

namespace Shantiri.GUI.Views;

/// <summary>Podstawowe opcje podglądu 3D. Ten sam pasek leży w rogu każdego podglądu.</summary>
public partial class PreviewBar : UserControl
{
    public static readonly DependencyProperty ViewportProperty = DependencyProperty.Register(nameof(Viewport), typeof(ModelViewport), typeof(PreviewBar));
    public static readonly DependencyProperty HasBattleProperty = DependencyProperty.Register(nameof(HasBattle), typeof(bool), typeof(PreviewBar), new(true));

    public PreviewBar() => InitializeComponent();

    public ModelViewport? Viewport { get => (ModelViewport?)GetValue(ViewportProperty); set => SetValue(ViewportProperty, value); }

    /// <summary>Czy pasek ma kamerę bitwy. Obiekt z mapy przygody w bitwie nie stoi.</summary>
    public bool HasBattle { get => (bool)GetValue(HasBattleProperty); set => SetValue(HasBattleProperty, value); }

    private void LookFromFront(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Front);

    private void LookFromSide(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Side);

    private void LookFromTop(object sender, RoutedEventArgs e) => Viewport?.LookFrom(ModelSide.Top);
}
