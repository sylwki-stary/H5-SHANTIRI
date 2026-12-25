using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Kość na podglądzie.</summary>
/// <param name="Name">Nazwa, którą widać po najechaniu.</param>
/// <param name="Parent">Numer kości nadrzędnej albo -1.</param>
/// <param name="Place">Miejsce w pozie z siatki.</param>
/// <param name="IsFree">Siatka z gry jej nie używa, więc to sam zaczep.</param>
/// <param name="IsUsed">Rusza zaznaczoną częścią.</param>
public sealed record BonePoint(string Name, int Parent, Vector3 Place, bool IsFree, bool IsUsed);

/// <summary>Szkielet narysowany na obrazie modelu dla jednej kamery i pozy. Widać go także przez ciało, bo kości są w środku.</summary>
internal sealed class BoneOverlay
{
    private const double Radius = 4, ChosenRadius = 7, HitDistance = 10; // W punktach ekranu.

    private readonly IReadOnlyList<BonePoint> _bones;
    private readonly (Point Place, float Depth)?[] _points;

    public BoneOverlay(IReadOnlyList<BonePoint> bones, ModelPose? pose, SceneCamera camera, Size area)
    {
        _bones = bones;
        var view = new ScreenView(camera, area);
        _points = [.. bones.Select((bone, number) =>
        {
            var place = pose is { Bones: { } moves } && number < moves.Length ? Vector3.Transform(bone.Place, moves[number]) : bone.Place;
            return view.CanSee(place) ? (view.Project(place), view.GetDepth(place)) : ((Point, float)?)null;
        })];
    }

    /// <summary>Numer kości pod myszą albo null. Z kilku równie bliskich wygrywa ta bliżej kamery.</summary>
    public int? Find(Point mouse)
    {
        var near = _points.Index().Where(point => point.Item is { } item && (item.Place - mouse).Length <= HitDistance).ToArray();
        return near.Length == 0 ? null : near.MinBy(point => (Math.Round((point.Item!.Value.Place - mouse).Length / 2), point.Item.Value.Depth)).Index;
    }

    /// <param name="owner">Podgląd, z którego są kolory i pismo.</param>
    public void Draw(DrawingContext context, int? hover, int? chosen, FrameworkElement owner)
    {
        var (back, line) = (new Pen(FindBrush("FrameBackground"), 4), new Pen(FindBrush("SecondaryText"), 1.5));
        // Kość główna leży na ziemi, a linia od niej do bioder tylko by zasłaniała nogi.
        foreach (var pen in new[] { back, line })
            for (var number = 0; number < _bones.Count; number++)
                if (_bones[number].Parent is >= 0 and var parent && _bones[parent].Parent >= 0 && _points[number] is { } end && _points[parent] is { } start)
                    context.DrawLine(pen, start.Place, end.Place);
        foreach (var number in Enumerable.Range(0, _bones.Count).OrderBy(number => number == chosen ? 2 : number == hover ? 1 : 0))
        {
            if (_points[number] is not { Place: var place })
                continue;
            var isLarge = number == chosen || number == hover;
            var (bone, radius) = (_bones[number], isLarge ? ChosenRadius : Radius);
            var color = FindBrush(number == chosen ? "Accent" : bone.IsUsed ? "SuccessText" : "PrimaryText");
            var edge = new Pen(FindBrush("FrameBackground"), 1.5);
            if (bone.IsFree)
            {
                // Zaczep ma inny kształt, a nie tylko kolor.
                context.PushTransform(new RotateTransform(45, place.X, place.Y));
                context.DrawRectangle(color, edge, new(place.X - radius, place.Y - radius, 2 * radius, 2 * radius));
                context.Pop();
            }
            else
                context.DrawEllipse(color, edge, place, radius, radius);
        }
        foreach (var number in new[] { chosen, hover }.OfType<int>().Distinct())
            if (number < _points.Length && _points[number] is { Place: var place })
                DrawName(_bones[number].Name, place);

        void DrawName(string name, Point place)
        {
            var text = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new(TextElement.GetFontFamily(owner), TextElement.GetFontStyle(owner), TextElement.GetFontWeight(owner), TextElement.GetFontStretch(owner)),
                TextElement.GetFontSize(owner), FindBrush("PrimaryText"), VisualTreeHelper.GetDpi(owner).PixelsPerDip);
            const double space = 6;
            // Nazwa przy prawym brzegu przechodzi na lewą stronę kości.
            var left = place.X + ChosenRadius + space;
            if (left + text.Width + 2 * space > owner.ActualWidth)
                left = Math.Max(0, place.X - ChosenRadius - 3 * space - text.Width);
            context.DrawRoundedRectangle(FindBrush("PanelBackground"), new(FindBrush("SecondaryText"), 1), new(left, place.Y - text.Height / 2 - space / 2, text.Width + 2 * space, text.Height + space), 4, 4);
            context.DrawText(text, new(left + space, place.Y - text.Height / 2));
        }

        Brush FindBrush(string key) => (Brush)owner.FindResource(key);
    }
}
