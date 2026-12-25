using System.Numerics;
using System.Text.Json;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class KitIconTests
{
    private static readonly SceneCamera Camera = new(new(1, 2, 3), 4, 30, -5, KitIcon.FieldOfView);
    private static readonly ModelContent Model = new("Model", [], default, Vector3.One, []);

    [Fact]
    public void Icon_has_a_clear_background_a_black_outline_and_the_colors_of_the_model()
    {
        const int size = 128;
        var icon = IconPainter.Paint(new Painter((x, y) => x is > 0.25f and < 0.75f && y > 0.25f), Model, null, Camera, size);

        Assert.Equal((size, size), (icon.Width, icon.Height));
        Assert.Equal([0, 0, 0, 0], Get(icon, 10, 10));
        Assert.Equal([40, 80, 160, 255], Get(icon, 64, 64));
        Assert.Equal([0, 0, 0, 255], Get(icon, 31, 64));
        Assert.Equal([0, 0, 0, 0], Get(icon, 27, 64));
        // Postać wychodzi poza dolny brzeg, więc obrys biegnie także tam.
        Assert.Equal([0, 0, 0, 255], Get(icon, 64, size - 2));
    }

    [Fact]
    public void Glass_keeps_its_color_and_lets_the_background_through()
    {
        var icon = IconPainter.Paint(new Painter((_, _) => true) { Opacity = 0.75f }, Model, null, Camera, 64);

        var pixel = Get(icon, 32, 32);
        Assert.InRange(pixel[3], 255 * 0.75f, 255);
        Assert.InRange(pixel[2], 100, 160);
    }

    [Fact]
    public void Light_turns_with_the_camera()
    {
        var painter = new Painter((_, _) => true);
        IconPainter.Paint(painter, Model, null, Camera, 32);
        IconPainter.Paint(painter, Model, null, Camera with { Yaw = 130 }, 32);

        Assert.Equal(100, painter.Lights[^1].Yaw - painter.Lights[0].Yaw, 0.01f);
    }

    [Fact]
    public void Icon_belongs_to_the_look_and_comes_back_from_the_disk()
    {
        var icon = KitIcon.Create(Camera) with { Clip = "Anims/idle.xdb#", Time = 0.5f };
        var kit = new ModelKit("Chłop", "Units/Peasant.xdb") { Look = new() { Icon = icon }, IsOnMap = false };

        var known = JsonSerializer.Deserialize<ModelKit>(JsonSerializer.Serialize(kit))!;

        Assert.Equal(icon, known.Look.Icon);
        Assert.Equal(Camera, known.Look.Icon!.Camera);
        Assert.False(known.IsOnMap);
        Assert.True(known.Look.IsOriginal);
        Assert.False(known.Look.IsSame(new()));
        Assert.Equal(icon, kit.Shuffle(new(1)).Icon);
        // Zestaw sprzed tej wersji programu nie ma tych pól.
        Assert.True(JsonSerializer.Deserialize<ModelKit>("""{"Name":"Chłop","Model":"Units/Peasant.xdb"}""")!.IsOnMap);
    }

    private static byte[] Get(TextureImage image, int x, int y) => image.Pixels[((y * image.Width + x) * 4)..][..4];

    /// <summary>Zamiast modelu rysuje jednokolorowy kształt.</summary>
    private sealed class Painter(Func<float, float, bool> isInside) : IModelRenderer
    {
        private static readonly Vector3 Color = new(160, 80, 40);

        public float Opacity { get; init; } = 1;
        public List<SceneLight> Lights { get; } = [];

        public TextureImage Draw(ModelContent model, ModelView view)
        {
            Lights.Add(view.Light);
            var pixels = new byte[view.Width * view.Height * 4];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var (x, y) = (i / 4 % view.Width, i / 4 / view.Width);
                var opacity = isInside((x + 0.5f) / view.Width, (y + 0.5f) / view.Height) ? Opacity : 0;
                var color = Color * opacity + view.Background * 255 * (1 - opacity);
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)MathF.Round(color.Z), (byte)MathF.Round(color.Y), (byte)MathF.Round(color.X), 255);
            }
            return new(view.Width, view.Height, pixels);
        }

        public SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) => null;
        public (int Part, int Triangle)? Find(ModelContent model, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) => null;
        public void Dispose()
        {
        }
    }
}
