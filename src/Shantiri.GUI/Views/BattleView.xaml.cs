using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Makieta pola bitwy do sprawdzania ruchów i wyglądu jednostek. Stan jest w <see cref="BattleModel"/>.</summary>
public partial class BattleView : UserControl, IResourceView
{
    public BattleView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Field.DataContext = new BattleModel((CoreSession)DataContext, FindColor);
            Model.IsVisible = IsVisible;
        };
        IsVisibleChanged += (_, _) =>
        {
            if (Field.DataContext is BattleModel model)
                model.IsVisible = IsVisible;
        };
    }

    private BattleModel Model => (BattleModel)Field.DataContext;

    void IResourceView.Show(string path) => Model.Open(path, null);

    /// <summary>Stawia na polu jednostkę z ruchami z projektu, także przed zapisem do moda.</summary>
    internal void Show(string path, string project) => Model.Open(path, project);

    private Vector3 FindColor(BattleColor kind)
    {
        var color = ((SolidColorBrush)FindResource($"Battle{kind}")).Color;
        return new Vector3(color.R, color.G, color.B) / 255;
    }

    private void Point(SceneRay? ray) => Model.Point(ray);

    private void Click(SceneRay ray) => Model.Click(ray);

    private void ResetCamera(object sender, RoutedEventArgs e) => Viewport.ResetCamera();

    private void TogglePause(object sender, RoutedEventArgs e) => Model.TogglePause();

    private void Attack(object sender, RoutedEventArgs e) => Model.Attack();

    private void Play(object sender, RoutedEventArgs e) => Model.Play((string)((Button)sender).Tag);

    private void PlayChosen(object sender, RoutedEventArgs e) => Model.PlayChosen();

    private void Stir(object sender, RoutedEventArgs e) => Model.Stir();

    private void Restart(object sender, RoutedEventArgs e) => Model.Restart();
}
