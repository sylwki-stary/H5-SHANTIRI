using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Models;
using Xunit;

namespace Shantiri.Render.Tests;

public sealed class ModelRendererTests
{
    private static readonly SceneCamera Camera = new(Vector3.Zero, 10, 0, 0, 35);

    [Fact]
    public void Camera_looks_along_y_with_z_up()
    {
        var view = ViewTransform.Create(Camera, Vector3.Zero, 2, 1);

        Assert.Equal(new(0, -10, 0), view.Eye);
        Assert.Equal(Vector2.Zero, Project(view, Vector3.Zero));
        Assert.True(Project(view, Vector3.UnitX).X > 0);
        Assert.True(Project(view, Vector3.UnitZ).Y > 0);
        Assert.InRange(Depth(view, new(0, -2, 0)), 0, 0.1f);
        Assert.InRange(Depth(view, new(0, 2, 0)), 0.9f, 1);
    }

    [Fact]
    public void Camera_turns_and_tilts_like_in_the_game()
    {
        var turned = ViewTransform.Create(Camera with { Yaw = 90, Pitch = -90 }, Vector3.Zero, 2, 1);

        Assert.InRange(Vector3.Distance(turned.Forward, -Vector3.UnitZ), 0, 0.001f);
        Assert.InRange(Vector3.Distance(turned.Eye, new(0, 0, 10)), 0, 0.001f);
        Assert.True(Project(turned, -Vector3.UnitX).Y > 0);
    }

    [Fact]
    public void Transparent_parts_are_last_and_go_from_the_farthest()
    {
        ModelMaterial[] materials =
        [
            new() { Alpha = MaterialAlpha.Transparent }, new() { Alpha = MaterialAlpha.Transparent },
            new() { Alpha = MaterialAlpha.Overlay, Priority = 5 }, new() { Alpha = MaterialAlpha.Decal }, new() { Alpha = MaterialAlpha.Test },
        ];
        var parts = Array.ConvertAll(materials, material => new ModelPart(new([], [], []), material));
        Vector3[] centers = [new(0, 1, 0), new(0, 9, 0), default, default, new(0, 5, 0)];

        Assert.Equal([4, 3, 2, 1, 0], DrawOrder.SortParts(parts, centers, [1, 1, 1, 1, 1], Vector3.UnitY).Select(draw => draw.Part));
    }

    [Fact]
    public void Fading_parts_write_depth_first_and_invisible_ones_are_skipped()
    {
        ModelMaterial[] materials = [new(), new(), new() { Alpha = MaterialAlpha.Overlay }, new() { Alpha = MaterialAlpha.Overlay }, new()];
        var parts = Array.ConvertAll(materials, material => new ModelPart(new([], [], []), material));

        Assert.Equal(
            [new(1, PartPass.Normal), new(3, PartPass.Normal), new(0, PartPass.Depth), new(0, PartPass.Fading), new(2, PartPass.Normal)],
            DrawOrder.SortParts(parts, new Vector3[5], [0.5f, 1, 0.5f, 1, 0], Vector3.UnitY));
    }

    [Fact]
    public void Vertices_follow_their_bones()
    {
        var vertex = new MeshVertex(Vector3.UnitX, Vector3.UnitX, default, default, 7);
        SkinWeights[] skin =
        [
            new(new(0.5f, 0, 0, 0), 128, 1),                                  // jedna kość: waga się nie liczy
            new(new(0.5f, 0.5f, 0, 0), 255 | 1 << 8, 0 | 2 << 8),             // położenie i normalna mają osobne wagi
            new(Vector4.One, 255, 200),                                       // numer spoza szkieletu to ostatnia kość
        ];
        var turn = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        Matrix4x4[] bones = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 0, 3), turn * Matrix4x4.CreateTranslation(0, 1, 0)];

        var moved = Skinning.Move(new([vertex, vertex, vertex], [], skin), bones);

        AssertNear(new(1, 0, 3), moved[0].Position);
        AssertNear(new(0.5f, 1, 0), moved[1].Position);
        AssertNear(Vector3.Normalize(new(255, 1, 0)), moved[1].Normal);
        AssertNear(new(0, 2, 0), moved[2].Position);
        Assert.Equal(7u, moved[2].Color);

        static void AssertNear(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0001f);
    }

    [Fact]
    public void Transparent_triangles_go_from_the_farthest()
    {
        var mesh = new MeshPart([At(0), At(1), At(2), At(3)], [0, 1, 2, 1, 2, 3, 0, 0, 3], []);

        Assert.Equal([1, 2, 3, 0, 1, 2, 0, 0, 3], DrawOrder.SortTriangles(mesh, mesh.Vertices, Vector3.UnitY));

        static MeshVertex At(float y) => new(new(0, y, 0), default, default, default, 0);
    }

    [Fact]
    public void Light_colors_are_relative_to_the_ambient_one()
    {
        var light = LightConstants.Create(SceneLight.Default with { Pitch = 90, Yaw = 0, Gloss = default });

        Assert.InRange(Vector3.Distance(light.ToSun, -Vector3.UnitX), 0, 0.001f);
        Assert.Equal(SceneLight.Default.Light - SceneLight.Default.Ambient, light.Light);
        Assert.Equal(new(0.25f), light.Gloss);
        Assert.Equal(light.Shade, light.Back(new()));
        Assert.Equal(light.Light * new Vector3(1, 0, 0), light.Back(new() { Translucency = new(1, 0, 0) }));
    }

    [Theory]
    [InlineData(0, 1, 0, 0)]
    [InlineData(12, 0.5f, 0.5f, 0)]
    [InlineData(24, 0, 0.5f, 0.5f)]
    [InlineData(40, 0, 0, 1)]
    public void Gloss_gets_sharper_with_the_factor(float factor, float dull, float medium, float sharp) =>
        Assert.Equal(new(dull, medium, sharp), LightConstants.GlossWeights(factor));

    // Rysowanie wymaga Windows. Poza nim test jest pominięty, a nie zaliczony.
    [Fact]
    public void Picture_shows_light_texture_and_background()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Niebieska tekstura, a ściana jest zwrócona prosto do słońca, które świeci wzdłuż osi Y.
        var texture = new ModelTexture([new(1, 1, [200, 0, 0, 255])], false, false);
        var light = SceneLight.Default with { Light = new(0.125f), Pitch = 90, Yaw = 90 };
        using var renderer = new ModelRenderer();

        Assert.Equal((100, 0, 0), Draw(new() { Texture = texture }));
        Assert.Equal((200, 0, 0), Draw(new() { Texture = texture, IsSelfLit = true }));
        // Biała tekstura szczegółów podwaja kolor.
        Assert.Equal((200, 0, 0), Draw(new() { Texture = texture, Detail = new([new(1, 1, [255, 255, 255, 255])], true, true) }));
        // Dodawanie do tła, które ma 51 w każdym kolorze.
        Assert.Equal((151, 51, 51), Draw(new() { Texture = texture, Alpha = MaterialAlpha.Transparent, IsAdditive = true }));

        // Zanikanie: ćwierć koloru ściany i trzy czwarte tła. Przy połowie wychodzi 125,5, a karty różnie to zaokrąglają.
        Assert.Equal((88, 38, 38), Draw(new() { Texture = texture, IsSelfLit = true }, new([], [0.25f])));
        // Ściana niewidoczna i ściana, którą kość wyniosła poza obraz.
        Assert.Equal((51, 51, 51), Draw(new() { Texture = texture }, new([], [0])));
        Assert.Equal((51, 51, 51), Draw(new() { Texture = texture }, new([Matrix4x4.CreateTranslation(50, 0, 0)], [1])));

        (int Blue, int Green, int Red) Draw(ModelMaterial material, ModelPose? pose = null)
        {
            MeshVertex[] corners = [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)];
            var model = new ModelContent("test", [new(new(corners, [0, 1, 2, 0, 2, 3], new SkinWeights[4]), material)], new(-1, 0, -1), new(1, 0, 1), []);
            var image = renderer.Draw(model, new(light, Camera, 64, 32, new(0.2f), pose));
            Assert.Equal((64, 32), (image.Width, image.Height));
            Assert.Equal(51, image.Pixels[0]);
            var middle = (16 * 64 + 32) * 4;
            return (image.Pixels[middle], image.Pixels[middle + 1], image.Pixels[middle + 2]);
        }

        static MeshVertex Corner(float x, float z) => new(new(x, 0, z), -Vector3.UnitY, default, default, uint.MaxValue);
    }

    private static Vector2 Project(ViewTransform view, Vector3 point) => new Vector2(Row(view, 0, point), Row(view, 1, point)) / Row(view, 3, point);

    private static float Depth(ViewTransform view, Vector3 point) => Row(view, 2, point) / Row(view, 3, point);

    private static float Row(ViewTransform view, int row, Vector3 point) => Vector4.Dot(view.Rows[row], new(point, 1));
}
