using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Device;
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
    public void Camera_may_lean_to_the_right()
    {
        var view = ViewTransform.Create(Camera with { Roll = 30 }, Vector3.Zero, 2, 1);

        // Prawa strona kamery jest niżej, więc to, co na jej poziomie, idzie na obrazie w górę.
        var side = Project(view, Vector3.UnitX);
        Assert.Equal(MathF.Tan(MathF.PI / 6), side.Y / side.X, 0.001f);
        Assert.InRange(Vector3.Distance(Vector3.UnitY, view.Forward), 0, 0.001f);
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
        AssertNear(new(1, 5, 3), Skinning.Move(new([vertex], [], skin[..1]), Array.ConvertAll(bones, bone => bone * Matrix4x4.CreateTranslation(0, 5, 0)))[0].Position);
        AssertNear(new(0.5f, 1, 0), moved[1].Position);
        AssertNear(Vector3.Normalize(new(255, 1, 0)), moved[1].Normal);
        AssertNear(new(0, 2, 0), moved[2].Position);
        Assert.Equal(7u, moved[2].Color);

        static void AssertNear(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected, actual), 0, 0.0001f);
    }

    [Fact]
    public void Missing_texture_has_one_white_square_in_four()
    {
        var picture = MissingPicture.Create();

        Assert.Equal([255, 0, 0, 0, 255], new[] { (3, 3), (4, 0), (0, 4), (4, 4), (8, 8) }.Select(at => (int)picture.Pixels[(at.Item2 * 128 + at.Item1) * 4]));
        Assert.All(Enumerable.Range(0, 128 * 128), i => Assert.Equal(255, picture.Pixels[i * 4 + 3]));
    }

    [Fact]
    public void Clouds_keep_their_place_while_fading()
    {
        ModelMaterial[] materials = [new() { Alpha = MaterialAlpha.Overlay, Kind = MaterialKind.Clouds, Priority = 1 }, new() { Alpha = MaterialAlpha.Overlay }];
        var parts = Array.ConvertAll(materials, material => new ModelPart(new([], [], []), material));

        Assert.Equal([0, 1], DrawOrder.SortParts(parts, new Vector3[2], [0.5f, 0.5f], Vector3.UnitY).Select(draw => draw.Part));
    }

    [Fact]
    public void Textures_spin_around_the_middle_or_slide()
    {
        Assert.Equal(new(1, 0, 0, 0), TextureMotion.Create(new(), 5));
        Assert.Equal(new(1, 0, 0, 0.5f), TextureMotion.Create(new() { Scroll = 0.5f }, 3));

        // Ćwierć obrotu: środek zostaje, a wszystkie cztery liczby są skończone i małe.
        var turn = TextureMotion.Create(new() { Spin = MathF.PI }, 0.5f);
        Assert.InRange(Vector4.Distance(new(0, 1, 1, 0), turn), 0, 0.0001f);
    }

    [Fact]
    public void Water_shows_frames_from_its_sheet()
    {
        ModelMaterial water = new() { Kind = MaterialKind.ReflectingWater };

        Assert.Equal(new(0.25f, 0, 0.25f, 0.25f), TextureMotion.Create(water, 5.5f * 0.075f));
        Assert.Equal(new(0.25f, 0, 0, 0), TextureMotion.Create(water with { Kind = MaterialKind.AnimatedWater }, 5.5f * 0.075f));
        Assert.Equal(new(0.1f, 0, 0, 0.1f), Vector4.Abs(TextureMotion.CreateSway(water, 0)));
        Assert.Equal(Vector4.Zero, TextureMotion.CreateSway(new(), 1));
    }

    [Fact]
    public void Wind_moves_high_vertices_more()
    {
        MeshVertex[] vertices = [new(new(5, 0, 10), default, default, default, 0), new(new(5, 0, 0), default, default, new(9), 0)];
        var material = new ModelMaterial { WindSpeed = 1 };

        var swing = Array.ConvertAll(MaterialShape.Create(new(new(vertices, [], []), material)).Vertices, vertex => vertex.Texture2);

        Assert.InRange(Vector2.Distance(new Vector2(MathF.Cos(1), MathF.Sin(1)) * 0.1f, swing[0]), 0, 0.001f);
        Assert.Equal(Vector2.Zero, swing[1]);
        Assert.Equal(new(2, 0, 0, 0.4f), TextureMotion.CreateSway(material, 0));
        Assert.Same(vertices, MaterialShape.Create(new(new(vertices, [], []), new())).Vertices);
    }

    [Fact]
    public void Surf_moves_only_on_a_map()
    {
        var surf = new ModelMaterial { Kind = MaterialKind.Surf };

        Assert.Equal(0, TextureMotion.FindSurfTime(surf, 9));
        Assert.Equal(0.5f, TextureMotion.FindSurfTime(surf with { IsFlowing = true }, 9)); // okres trwa 6 sekund
        Assert.Equal(Vector4.Zero, TextureMotion.CreateSway(surf with { IsFlowing = true }, 1)); // przesuwa ją fala, a nie kołysanie
        Assert.NotEqual(Vector4.Zero, TextureMotion.CreateSway(new() { Kind = MaterialKind.Water, IsFlowing = true }, 1));
    }

    [Fact]
    public void Camera_sees_only_what_is_in_front_of_it_and_large_enough()
    {
        var view = ViewTransform.Create(Camera, Vector3.Zero, 5, 1); // oko w (0, -10, 0), pół obrazu na tej odległości to 3,15

        Assert.True(view.Sees(Vector3.Zero, default));
        Assert.True(view.Sees(new(4, 0, 0), Vector3.One));
        Assert.False(view.Sees(new(4.5f, 0, 0), Vector3.One));
        Assert.False(view.Sees(new(0, -12, 0), Vector3.One));
        Assert.Equal(1, view.FindSize(new(0, -10, 0), 1));
        Assert.InRange(view.FindSize(Vector3.Zero, 1), 0.35f, 0.36f);
        Assert.InRange(view.FindSize(new(0, 1000, 0), 1), 0, 0.004f);
    }

    [Fact]
    public void Placed_part_has_its_own_box_and_sways_in_its_own_time()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        using var device = new GraphicsDevice(0);
        var part = new ModelPart(new([new(new(0, 0, 0), Vector3.UnitZ, default, default, 0), new(new(2, 4, 6), Vector3.UnitZ, default, default, 0)], [0, 1, 0], []), new());
        using var buffers = new PartBuffers(device, part);
        var place = Matrix4x4.CreateScale(2) * Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 0, 0);

        var placed = new PlacedPart(part, buffers, place, 1);

        Assert.InRange(Vector3.Distance(new(2, 0, 0), placed.Min), 0, 0.001f);
        Assert.InRange(Vector3.Distance(new(10, 4, 12), placed.Max), 0, 0.001f);
        Assert.Equal(0.5f, placed.GetRows()[3].X, 0.001f);
        Assert.NotEqual(0, placed.FindWindPhase());
        Assert.Equal(0, new PlacedPart(part, buffers, Matrix4x4.Identity, 1).FindWindPhase());
    }

    [Fact]
    public void Picture_keeps_its_size_and_place_with_any_graphics_settings()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        var wall = new ModelContent("quad", [new(new([.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), -Vector3.UnitY, default, default, uint.MaxValue))],
            [0, 1, 2, 0, 2, 3], []), new() { Texture = new([new(1, 1, [200, 0, 0, 255])], false, false), IsSelfLit = true })], new(-1, 0, -1), new(1, 0, 1), []);
        using var renderer = new ModelRenderer();

        foreach (var settings in new GraphicsSettings[] { new(), new() { Smoothing = 0 }, new() { Smoothing = 8, Detail = 2, ShadowSide = 4096 }, new() { Smoothing = 0, Detail = 1.5f }, new() { Card = "removed" } })
        {
            renderer.Settings = settings;
            var image = renderer.Draw(wall, new(SceneLight.Default, Camera, 101, 51, default));
            Assert.Equal((101, 51), (image.Width, image.Height));
            Assert.Equal((200, 0), (image.Pixels[(25 * 101 + 50) * 4], image.Pixels[(25 * 101 + 80) * 4]));
        }
    }

    [Fact]
    public void Picture_of_a_map_repeats_models_and_moves_the_surf()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        var wall = CreateModel(new() { Texture = Flat(200), IsSelfLit = true }, default, default);
        using var renderer = new ModelRenderer();

        // Kwadrat ma 2 jednostki, a stoi w środku obrazu albo 4 jednostki obok.
        Assert.Equal((200, 0), Draw([new(wall, Matrix4x4.Identity)]));
        Assert.Equal((0, 200), Draw([new(wall, Matrix4x4.CreateTranslation(4, 0, 0))]));
        Assert.Equal((200, 200), Draw([new(wall, Matrix4x4.CreateTranslation(4, 0, 0)), new(wall, Matrix4x4.Identity)]));
        Assert.Equal((0, 0), Draw([new(wall, Matrix4x4.CreateTranslation(0, -30, 0))])); // za kamerą
        // Ten sam model w ruchu, w dwóch miejscach.
        var still = new ModelPose([], [1]);
        PosedModel[] posed = [new(wall, Matrix4x4.Identity, still), new(wall, Matrix4x4.CreateTranslation(4, 0, 0), still)];
        Assert.Equal((200, 200), Draw([], pose: new([], []) { Models = posed }));
        Assert.Equal((200, 0), Draw([], pose: new([], []) { Models = posed[..1] }));

        // Krawędź fali na początku okresu jest niewidoczna, a w połowie dochodzi 4 jednostki dalej.
        var surf = new ModelMaterial { Texture = Flat(200), IsSelfLit = true, Kind = MaterialKind.Surf, Alpha = MaterialAlpha.Overlay, UsesVertexAlpha = true, CastsShadow = false, IsFlowing = true };
        var wave = CreateModel(surf, new(1, 1), new(4, 0));
        Assert.Equal((0, 0), Draw([new(wave, Matrix4x4.Identity)]));
        Assert.Equal((0, 200), Draw([new(wave, Matrix4x4.Identity)], seconds: 3));
        Assert.Equal((0, 0), Draw([new(CreateModel(surf with { IsFlowing = false }, new(1, 1), new(4, 0)), Matrix4x4.Identity)], seconds: 3));

        (int Middle, int Side) Draw(PlacedModel[] props, ModelPose? pose = null, float seconds = 0)
        {
            var map = new ModelContent("map", [], new(-9, -9, -1), new(9, 9, 1), []) { Scene = new([], [], Camera, null) { Props = props, IsMap = true } };
            var image = renderer.Draw(map, new(SceneLight.Default, Camera, 128, 32, default, pose, seconds));
            return (Blue(64), Blue(64 + 20)); // 4 jednostki to 20 punktów

            int Blue(int x) => image.Pixels[(16 * 128 + x) * 4];
        }

        static ModelContent CreateModel(ModelMaterial material, Vector2 texture, Vector2 reach) => new("quad",
            [new(new([.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), -Vector3.UnitY, texture, reach, uint.MaxValue))],
                [0, 1, 2, 0, 2, 3], []), material)], new(-1, 0, -1), new(1, 0, 1), []);

        static ModelTexture Flat(byte blue) => new([new(1, 1, [blue, 0, 0, 255])], false, false);
    }

    [Fact]
    public void Mirrors_come_after_solid_parts_and_the_sky_before()
    {
        ModelMaterial[] materials =
        [
            new() { MetalMirror = 1 }, new() { DielMirror = 1, Alpha = MaterialAlpha.Transparent }, new() { Alpha = MaterialAlpha.Overlay },
            new() { Alpha = MaterialAlpha.Overlay, Kind = MaterialKind.Sky, Priority = 9 }, new() { Alpha = MaterialAlpha.Overlay, Kind = MaterialKind.Terrain },
        ];
        var parts = Array.ConvertAll(materials, material => new ModelPart(new([], [], []), material));

        Assert.Equal(
            [new(3, PartPass.Normal), new(0, PartPass.Normal), new(4, PartPass.Normal), new(2, PartPass.Normal), new(0, PartPass.Mirror), new(1, PartPass.Normal)],
            DrawOrder.SortParts(parts, new Vector3[5], [1, 1, 1, 1, 1], Vector3.UnitY));
        Assert.DoesNotContain(DrawOrder.SortParts(parts, new Vector3[5], [0.5f, 1, 1, 1, 1], Vector3.UnitY), draw => draw.Pass == PartPass.Mirror);
    }

    [Fact]
    public void Shadow_map_holds_the_whole_model_and_needs_slanted_light()
    {
        var (min, max) = (new Vector3(-1, -2, 0), new Vector3(3, 4, 5));
        var light = SceneLight.Default with { ShadowDirection = (60, 10), MaxShadowHeight = 10 };

        var shadow = ShadowProjection.Create(light, min, max)!;

        Assert.Equal(0.1f, shadow.HeightScale);
        foreach (var row in new[] { shadow.RowU, shadow.RowV })
        {
            float[] places = [.. Enumerable.Range(0, 8).Select(i => Vector4.Dot(row, new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z, 1)))];
            Assert.Equal((0.045f, 0.955f), (MathF.Round(places.Min(), 3), MathF.Round(places.Max(), 3)));
            // Punkty na jednym promieniu mają to samo miejsce na mapie.
            Assert.InRange(Vector4.Dot(row, new(LightConstants.FindDirection(60, 10), 0)), -0.0001f, 0.0001f);
        }
        Assert.Null(ShadowProjection.Create(light with { ShadowDirection = null, Pitch = 90 }, min, max));
    }

    [Fact]
    public void Reflection_is_the_scene_mirrored_in_the_water_upside_down()
    {
        var camera = Camera with { Pitch = -30, Yaw = 20, Target = new(1, 2, 3) };
        var straight = ViewTransform.Create(camera, Vector3.Zero, 5, 1.5f);
        var mirrored = ViewTransform.CreateMirrored(camera, Vector3.Zero, 5, 1.5f, 1);

        var expected = Project(straight, new(1, 2, -1.5f));
        Assert.InRange(Vector2.Distance(expected with { Y = -expected.Y }, Project(mirrored, new(1, 2, 3.5f))), 0, 0.0001f);
        Assert.InRange(Vector3.Distance(straight.Eye with { Z = 2 - straight.Eye.Z }, mirrored.Eye), 0, 0.0001f);

        // Płaszczyzna w układzie obrazu daje ten sam znak i liczbę co w świecie.
        var point = new Vector3(1, 2, 3.5f);
        var clip = new Vector4(Row(mirrored, 0, point), Row(mirrored, 1, point), Row(mirrored, 2, point), Row(mirrored, 3, point));
        Assert.InRange(Vector4.Dot(mirrored.FindClipPlane(new(0, 0, 1, -0.8f)), clip), 2.69f, 2.71f);
    }

    [Fact]
    public void Clouds_slide_over_the_ground_and_repeat()
    {
        var shadow = ShadowProjection.Create(SceneLight.Default with { ShadowDirection = (60, 10) }, new(-10, -10, 0), new(30, 40, 5))!;
        // Dwa punkty odległe o 50 jednostek wzdłuż osi mapy cienia mają w tej osi ten sam obraz. Osie nie są do siebie prostopadłe.
        var (axisU, axisV) = (Vector3.Normalize(new(shadow.RowU.X, shadow.RowU.Y, shadow.RowU.Z)), Vector3.Normalize(new(shadow.RowV.X, shadow.RowV.Y, shadow.RowV.Z)));

        Assert.Equal(Find(default, 0).X + 1, Find(axisV * 50, 0).X, 0.001f);
        Assert.Equal(Find(default, 0).Y + 1, Find(axisU * 50, 0).Y, 0.001f);
        Assert.InRange(Vector2.Distance(Find(default, 0) + new Vector2(0.4f, 0.2f), Find(default, 10)), 0, 0.001f);
        Assert.InRange(Vector2.Distance(Vector2.Zero, Find(default, 0)), 0, 0.001f);

        Vector2 Find(Vector3 point, float seconds)
        {
            var place = shadow.FindCloudPlace(seconds);
            return new Vector2(Vector4.Dot(shadow.RowV, new(point, 1)), Vector4.Dot(shadow.RowU, new(point, 1))) * new Vector2(place.X, place.Y) + new Vector2(place.Z, place.W);
        }
    }

    [Fact]
    public void Fog_takes_its_color_from_the_panorama()
    {
        // Trzy kolumny: niebieska, zielona i czerwona. Górny wiersz to patrzenie w niebo, a dolny jest czarny.
        var panorama = new TextureImage(3, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, .. new byte[12]]);
        var fog = new SceneFog(new(0.5f), 0, 1, 0, 1) { Panorama = panorama };

        Assert.Equal(new(0.5f), LightConstants.FindFogColor(fog with { Panorama = null }, Vector3.UnitX));
        Assert.Equal(Vector3.UnitZ, LightConstants.FindFogColor(fog, Vector3.UnitX));
        Assert.InRange(Vector3.Distance(new(0, 0.5f, 0.5f), LightConstants.FindFogColor(fog, -Vector3.UnitY)), 0, 0.001f); // ćwierć obrotu to pół kolumny
        Assert.InRange(Vector3.Distance(new(0.5f, 0.5f, 0), LightConstants.FindFogColor(fog, Vector3.UnitY)), 0, 0.001f);
        Assert.Equal(Vector3.Zero, LightConstants.FindFogColor(fog, -Vector3.UnitZ));
    }

    [Fact]
    public void Rain_falls_from_the_second_second_around_the_camera()
    {
        var picture = CreatePicture([255, 255, 255, 255]);
        var eye = new Vector3(100, 60, 40);

        Assert.Empty(RainDrop.Create([picture], eye, 1.02f));
        // W drugiej chwili brakuje jeszcze co 64. kropli.
        Assert.InRange(RainDrop.Create([picture], eye, 1.5f).Count, 81 * 81 * 0.9f, 81 * 81 - 1);
        Assert.Equal(81 * 81, RainDrop.Create([picture], eye, 2.05f).Count);
        Assert.Empty(RainDrop.Create([], eye, 5));
        var drops = RainDrop.Create([picture, picture, null, picture], eye, 5);
        var later = RainDrop.Create([picture, picture, null, picture], eye, 5.01f);

        // Pusty obrazek nie rysuje swojej czwartej części z 81 na 81 pól.
        Assert.InRange(drops.Count, 81 * 81 * 0.6f, 81 * 81 * 0.9f);
        Assert.All(drops, drop => Assert.InRange(Vector2.Distance(new(eye.X, eye.Y), new(drop.Position.X, drop.Position.Y)), 0, 75));
        // Krople są poniżej oka, na odcinku 60 jednostek z rozrzutem do 10.
        Assert.All(drops, drop => Assert.InRange(drop.Position.Z - eye.Z, -70, 10));
        // Kropla spada pół jednostki na każdy krok czasu, a w sekundzie jest ich niecałe sto.
        Assert.Equal(-0.488f, later[0].Position.Z - drops[0].Position.Z, 0.01f);

        var corners = new SpriteVertex[4];
        drops[0].WriteCorners(corners);
        Assert.Equal(0.033f, Vector3.Distance(corners[0].Position, corners[1].Position), 0.001f);
        Assert.Equal(1.75f, corners[3].Position.Z - corners[0].Position.Z, 0.001f);
    }

    [Fact]
    public void Sun_flares_lie_on_a_line_through_the_middle()
    {
        var image = new ModelTexture([new(64, 32, new byte[64 * 32 * 4])], false, false);
        var flares = new SunFlares(90, 0, [new(image, 1, 0, false), new(image, -1, 0, true)], image);
        var sun = new Vector2(0.5f, 0); // połowa drogi od środka do prawego brzegu, czyli 256 z 640 jednostek

        var quads = SunGlare.CreateQuads(flares, sun, 1);

        Assert.Equal(3, quads.Pictures.Length);
        Assert.Equal([new(0.5f, 0), new(-0.5f, 0), Vector2.Zero], Enumerable.Range(0, 3).Select(Middle));
        Assert.Equal(64f / 512, quads.Vertices[1].Position.X - quads.Vertices[0].Position.X, 0.001f);
        Assert.All(quads.Vertices[..4], vertex => Assert.Equal(uint.MaxValue, vertex.Color));
        Assert.All(quads.Vertices[4..8], vertex => Assert.InRange((float)(vertex.Color >> 24), 255 * 0.54f, 255 * 0.66f));
        Assert.All(quads.Vertices[8..], vertex => Assert.Equal((153u, 0.6f), (vertex.Color >> 24, MathF.Round(MathF.Abs(vertex.Position.X), 3))));

        Vector2 Middle(int quad)
        {
            var sum = Vector3.Zero;
            foreach (var vertex in quads.Vertices.AsSpan(quad * 4, 4))
                sum += vertex.Position;
            return new(MathF.Round(sum.X / 4, 3), MathF.Round(sum.Y / 4, 3));
        }
    }

    [Fact]
    public void Sun_flares_fade_when_something_hides_the_sun()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        using var device = new GraphicsDevice(0);
        // Promienie lecą naprzeciw kamery, a ściana stoi do słońca przodem albo tyłem.
        var view = ViewTransform.Create(Camera, Vector3.Zero, 2, 1);
        var flares = new SunFlares(90, 270, [new(new([new(1, 1, [255, 255, 255, 255])], false, false), 1, 0, false)], null);
        Assert.InRange(Vector3.Distance(Vector3.UnitY, -LightConstants.FindDirection(90, 270)), 0, 0.001f);
        MeshVertex[] corners = [.. new Vector2[] { new(-1, -1), new(1, -1), new(0, 1) }.Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), default, default, default, 0))];
        var (front, back) = (new ModelPart(new(corners, [0, 2, 1], []), new()), new ModelPart(new(corners, [0, 1, 2], []), new()));
        using var frontBuffers = new PartBuffers(device, front);
        using var backBuffers = new PartBuffers(device, back);
        PlacedPart wall = new(front, frontBuffers, Matrix4x4.Identity, 1), away = new(back, backBuffers, Matrix4x4.Identity, 1);
        var glare = new SunGlare();

        Assert.NotNull(glare.Update(flares, view, [away, new(front, frontBuffers, Matrix4x4.CreateTranslation(9, 0, 0), 1)], 0));
        Assert.Equal(204u, glare.Update(flares, view, [wall], 0.1f)!.Vertices[0].Color >> 24, 1u); // pełne gaśnięcie trwa pół sekundy
        Assert.Null(glare.Update(flares, view, [wall], 1));
        Assert.Null(new SunGlare().Update(flares, view, [wall], 0));
        Assert.Null(glare.Update(flares, ViewTransform.Create(Camera with { Yaw = 90 }, Vector3.Zero, 2, 1), [], 9)); // słońce poza ekranem
    }

    [Fact]
    public void Rain_stays_around_the_camera()
    {
        // Kamera patrzy pod kątem 45 stopni z punktu nad ziemią, więc środkiem ekranu jest cel na poziomie zero.
        var view = ViewTransform.Create(Camera with { Pitch = -45, Target = new(100, 50, 0) }, Vector3.Zero, 2, 1);
        var area = new ParticleArea(new(10, 20), Matrix4x4.CreateTranslation(3, 0, 0));

        var moved = SpriteQuads.MoveToCamera(new(4, 1, 7), area, view);

        // Kopie o całe komórki bliżej środka, liczone w układzie nagrania. W osi X następna byłaby bliżej, ale za środkiem.
        Assert.InRange(Vector3.Distance(new(94, 41, 7), moved), 0, 0.001f);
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

    [Fact]
    public void Particles_face_the_camera_from_the_farthest()
    {
        var view = ViewTransform.Create(Camera, Vector3.Zero, 2, 1); // prawo to X, góra to Z
        var picture = CreatePicture([255, 255, 255, 255]);
        var near = new ParticleSprite(picture, Vector3.Zero, new(2, 4), new(1, 0), MathF.PI / 2, 7, 0, 0, 0);

        var quads = SpriteQuads.Create([near, near with { Position = new(0, 5, 0) }, near with { Position = new(0, 5.01f, 0), Priority = 2 }], view);

        Assert.Equal([5, 4.99f, 0], quads.Depths.Select(depth => MathF.Round(depth, 3)));
        // Pivot przesuwa o połowę boku w lewo, a potem wszystko obraca się o ćwierć obrotu, więc obrazek leży na boku.
        Vector2[] expected = [new(2, -2), new(2, 0), new(-2, 0), new(-2, -2)];
        for (var i = 0; i < 4; i++)
            Assert.InRange(Vector2.Distance(expected[i], new(quads.Vertices[8 + i].Position.X, quads.Vertices[8 + i].Position.Z)), 0, 0.001f);
        // Początek obrazka jest na dole, a rogi mają różną głębokość.
        Assert.Equal([new(0.125f), new(0.875f, 0.125f), new(0.875f), new(0.125f, 0.875f)], quads.Vertices[8..].Select(vertex => vertex.Texture));
        Assert.Equal([0.06f, -0.15f, 0.21f, -0.36f], quads.Vertices[8..].Select(vertex => MathF.Round(vertex.Position.Y, 3)));
    }

    [Fact]
    public void Effect_lights_are_cubed_and_scaled_by_the_scene()
    {
        var points = LightConstants.CreatePoints([new(new(1, 2, 3), 2, new(0.5f, 1, 0))], new(2, 1, 1));

        Assert.Equal(EffectContent.MaxLights * 2, points.Length);
        Assert.Equal(new(1, 2, 3, 0.25f), points[0]);
        Assert.Equal(new(1, 1, 0, 0), points[EffectContent.MaxLights]);
        Assert.Equal(-1, LightConstants.CreateLitPart(default, Vector3.One, isAnimated: false).W);
        Assert.Equal(0.75f, LightConstants.CreateLitPart(default, Vector3.One, isAnimated: true).W);
    }

    [Fact]
    public void Part_gets_only_the_lights_that_reach_it()
    {
        PointLight[] lights = [Light(3), Light(9), Light(2) with { IsStill = true }, .. Enumerable.Range(0, EffectContent.MaxLights).Select(_ => Light(4))];

        var found = LightConstants.FindLights(lights, new(-1), new(1), hasLightmap: false);

        Assert.Equal(EffectContent.MaxLights, found.Length);
        Assert.Equal([lights[2], lights[0]], found[..2]);
        // Nieruchome światło jest już w gotowym obrazie.
        Assert.DoesNotContain(lights[2], LightConstants.FindLights(lights, new(-1), new(1), hasLightmap: true));

        static PointLight Light(float x) => new(new(x, 0, 0), 5, Vector3.One);
    }

    [Fact]
    public void Shadow_of_a_scene_covers_only_what_the_camera_sees()
    {
        var light = SceneLight.Default with { Pitch = 0 }; // prosto w dół
        var view = ViewTransform.Create(Camera with { Target = new(0, 0, 5) }, Vector3.Zero, 1, 1);

        var shadow = ShadowProjection.CreateForView(light, new(-900, -900, -9), new(900, 900, 9), view)!;

        // Kamera stoi w punkcie (0, -10) i patrzy na północ. Widać 200 jednostek, czyli po 63 na boki.
        Assert.InRange(1 / new Vector3(shadow.RowU.X, shadow.RowU.Y, shadow.RowU.Z).Length(), 100, 250);
        Assert.InRange(1 / new Vector3(shadow.RowV.X, shadow.RowV.Y, shadow.RowV.Z).Length(), 100, 250);
        Assert.Null(ShadowProjection.CreateForView(light, new(-900, -900, -9), new(900, -800, 9), view));
    }

    [Fact]
    public void Picture_of_the_ground_keeps_its_stripes_with_sharp_textures()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Paski biegną od kamery w głąb. Z bliska do poziomu gruntu zwykły filtr zlewa je w jednolity kolor.
        const int side = 64;
        var levels = Enumerable.Range(0, 7).Select(level => side >> level).Select(size => new TextureImage(size, size,
            [.. Enumerable.Range(0, size * size).SelectMany(at => Enumerable.Repeat((byte)(size < 16 ? 128 : at % size / (size / 16) % 2 * 255), 4))]));
        var material = new ModelMaterial { Texture = new([.. levels], true, true), IsSelfLit = true, CastsShadow = false };
        var ground = new ModelContent("ground", [new(new([.. new Vector2[] { new(-20, -20), new(20, -20), new(20, 80), new(-20, 80) }
            .Select(corner => new MeshVertex(new(corner, 0), Vector3.UnitZ, corner / 4, default, uint.MaxValue))], [0, 1, 2, 0, 2, 3], []), material)], new(-20, -20, 0), new(20, 80, 0), []);
        using var renderer = new ModelRenderer();

        var (plain, sharp) = (FindContrast(false), FindContrast(true));

        Assert.True(sharp > plain * 2 && sharp > 40, $"zwykły filtr: {plain}, ostrzejszy: {sharp}");

        int FindContrast(bool isSharp)
        {
            var image = renderer.Draw(ground, new(SceneLight.Default, Camera with { Pitch = -6 }, 256, 128, default) { SharpTextures = isSharp });
            var row = Enumerable.Range(64, 128).Select(x => image.Pixels[(64 * 256 + x) * 4]).ToArray();
            return row.Max() - row.Min();
        }
    }

    [Fact]
    public void Picture_can_lose_its_textures_or_show_only_the_edges()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Kwadrat z dwóch trójkątów: krawędź między nimi biegnie przez środek, a tekstura jest niebieska.
        var texture = new ModelTexture([new(1, 1, [200, 0, 0, 255])], false, false);
        var hole = new ModelTexture([new(1, 1, [200, 0, 0, 0])], false, false);
        var light = SceneLight.Default with { Light = new(0.125f), Pitch = 90, Yaw = 90 };
        using var renderer = new ModelRenderer();

        var (middle, side) = Draw(new() { Texture = texture }, SurfaceView.Plain);
        Assert.Equal(middle, side);
        Assert.Equal((side.Blue, side.Blue), (side.Green, side.Red));
        Assert.InRange(side.Blue, 60, 80); // Połowa odcienia bez tekstury, bo tyle jest światła.
        // Dziury zostają, a materiał bez tekstury, świecący dodatek i znak programu się nie zmieniają.
        Assert.Equal((51, 51, 51), Draw(new() { Texture = hole, Alpha = MaterialAlpha.Test }, SurfaceView.Plain).Side);
        foreach (var same in new ModelMaterial[] { new() { Color = new(0, 1, 0) }, new() { Texture = texture, Alpha = MaterialAlpha.Transparent, IsAdditive = true }, new() { Texture = texture, IsMark = true } })
            Assert.Equal(Draw(same, SurfaceView.Textured), Draw(same, SurfaceView.Plain));
        // Gotowe światło sceny działa też bez tekstury.
        var white = new ModelTexture([new(1, 1, [255, 255, 255, 255])], false, false);
        Assert.True(Draw(new() { Texture = texture }, SurfaceView.Plain, lightmap: white).Side.Red > side.Red);

        // Krawędzie na powierzchni zmieniają środek, a reszta zostaje taka sama.
        var plain = Draw(new() { Texture = texture }, SurfaceView.Textured);
        var edged = Draw(new() { Texture = texture }, SurfaceView.Textured, edges: true);
        Assert.Equal(plain.Side, edged.Side);
        Assert.True(edged.Middle.Red > plain.Middle.Red + 40, $"bez krawędzi: {plain.Middle}, z nimi: {edged.Middle}");

        // Sama siatka: między krawędziami widać tło, także w scenie z mgłą.
        foreach (var isScene in new[] { false, true })
        {
            var wires = Draw(new() { Texture = texture }, SurfaceView.Wires, isScene: isScene);
            Assert.Equal((51, 51, 51), wires.Side);
            Assert.True(wires.Middle.Red > 80, $"krawędź: {wires.Middle}");
        }
        // Następny zwykły obraz nie ma po siatce żadnego śladu.
        Assert.Equal(plain, Draw(new() { Texture = texture }, SurfaceView.Textured));

        ((int Blue, int Green, int Red) Middle, (int Blue, int Green, int Red) Side) Draw(ModelMaterial material, SurfaceView surface, bool edges = false, ModelTexture? lightmap = null, bool isScene = false)
        {
            MeshVertex[] corners = [.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), -Vector3.UnitY, default, default, uint.MaxValue))];
            var wall = new ModelContent("wall", [new(new(corners, [0, 1, 2, 0, 2, 3], []), material) { Lightmap = lightmap }], new(-1, 0, -1), new(1, 0, 1), []);
            if (isScene)
                wall = wall with { Parts = [], Scene = new([], [], Camera, null) { Props = [new(wall, Matrix4x4.Identity)] } };
            var image = renderer.Draw(wall, new(light with { Fog = isScene ? new(Vector3.UnitX, 1, 2, 0, 1) : null }, Camera, 128, 128, new(0.2f)) { Surface = surface, ShowsEdges = edges });
            return (Read(64, 64), Read(70, 50));

            (int, int, int) Read(int x, int y) => (image.Pixels[(y * 128 + x) * 4], image.Pixels[(y * 128 + x) * 4 + 1], image.Pixels[(y * 128 + x) * 4 + 2]);
        }
    }

    [Fact]
    public void Picture_shows_squares_in_place_of_a_missing_texture()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Cała ściana pokazuje kawałek obrazu wokół jednego punktu: raz środek białego kwadratu, raz środek czarnego.
        using var renderer = new ModelRenderer();

        Assert.Equal([(255, 255, 255), (0, 0, 0)], new[] { 2f, 6f }.Select(Draw));

        (int, int, int) Draw(float at)
        {
            MeshVertex[] corners = [.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }
                .Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), -Vector3.UnitY, new((at + corner.X * 0.1f) / 128, (2 + corner.Y * 0.1f) / 128), default, uint.MaxValue))];
            var wall = new ModelContent("wall", [new(new(corners, [0, 1, 2, 0, 2, 3], []), new() { IsTextureMissing = true, IsSelfLit = true })], new(-1, 0, -1), new(1, 0, 1), []);
            var pixels = renderer.Draw(wall, new(SceneLight.Default, Camera, 64, 64, new(0.2f))).Pixels;
            var middle = (32 * 64 + 32) * 4;
            return (pixels[middle], pixels[middle + 1], pixels[middle + 2]);
        }
    }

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

        // Zanikanie: krycie działa na kolor i jeszcze raz przy mieszaniu, więc z 200 zostaje 12,5, a z tła 38,25.
        var fading = Draw(new() { Texture = texture, IsSelfLit = true }, new([], [0.25f]));
        Assert.InRange(fading.Blue, 50, 51);
        Assert.Equal((38, 38), (fading.Green, fading.Red));
        // Część z dziurami pojawia się dopiero wtedy, gdy krycie przekroczy próg testu.
        Assert.Equal((51, 51, 51), Draw(new() { Texture = texture, IsSelfLit = true, Alpha = MaterialAlpha.Test }, new([], [0.4f])));
        Assert.InRange(Draw(new() { Texture = texture, IsSelfLit = true, Alpha = MaterialAlpha.Test }, new([], [0.5f])).Blue, 75, 76);
        // Część z gotowym światłem zasłania tło od początku i rozjaśnia się od czerni.
        var baked = Draw(new() { Texture = texture, IsSelfLit = true }, new([], [0.25f]), new([new(1, 1, [0, 0, 0, 255])], false, false));
        Assert.InRange(baked.Blue, 0, 51);
        Assert.Equal((0, 0), (baked.Green, baked.Red));
        // Ściana niewidoczna i ściana, którą kość wyniosła poza obraz.
        Assert.Equal((51, 51, 51), Draw(new() { Texture = texture }, new([], [0])));
        Assert.Equal((51, 51, 51), Draw(new() { Texture = texture }, new([Matrix4x4.CreateTranslation(50, 0, 0)], [1])));

        // Cząsteczka przed ścianą, za nią i w połowie przezroczysta. Obrazek ma wyzerowany brzeg, więc liczy się tylko jego środek.
        var white = new ModelMaterial { Texture = texture, IsSelfLit = true };
        Assert.Equal((200, 80, 0), Draw(white, Particle(-1, 0xFF00FF00)));
        Assert.Equal((200, 0, 0), Draw(white, Particle(1, 0xFF00FF00)));
        Assert.Equal((200, 40, 0), Draw(white, Particle(-1, 0x8000FF00)));
        // Dym przyciemnia się razem ze światłem sceny.
        Assert.Equal((200, 40, 0), Draw(white, Particle(-1, 0xFF00FF00, takesLightColor: true)));
        // Czarna, nieprzezroczysta cząsteczka zasłania tło za częścią przezroczystą albo także tę część.
        var glass = white with { Alpha = MaterialAlpha.Transparent, IsAdditive = true };
        Assert.Equal((200, 0, 0), Draw(glass, Particle(1, 0xFF000000, cover: 255)));
        Assert.Equal((0, 0, 0), Draw(glass, Particle(-1, 0xFF000000, cover: 255)));
        // Światło efektu dodaje się do słońca jako sześcian: ściana ma (0,125; 0,125; 0,125), a światło 0,25 czerwieni z odległości 1.
        var lamp = new ModelPose([], [1]) { Lights = [new(new(0, -1, 0), 1000, new(0, 0, 0.25f))] };
        Assert.InRange(Draw(new() { Texture = texture }, lamp).Blue, 206, 210);
        Assert.Equal(200, Draw(white, lamp).Blue);

        // Model efektu stoi przed ścianą, ma własne miejsce, pozę i krycie. Sam też jest widoczny, kiedy obiekt nie ma części.
        Assert.Equal((0, 200, 0), Draw(white, Extra(-1, 1)));
        Assert.Equal((200, 0, 0), Draw(white, Extra(1, 1)));
        Assert.Equal((200, 0, 0), Draw(white, Extra(-1, 0)));
        Assert.Equal((0, 200, 0), Draw(new(), Extra(-1, 1) with { Opacity = [0] }));

        // Chmury mieszają się kryciem tekstury i przesuwają ją z czasem.
        ModelTexture half = new([new(1, 1, [200, 0, 0, 128])], true, true);
        Assert.InRange(Draw(new() { Texture = half, Alpha = MaterialAlpha.Overlay, Kind = MaterialKind.Clouds }).Blue, 120, 130);

        ModelPose Extra(float y, float opacity) => new([], [1])
        {
            Models = [new(CreateWall(new() { Texture = new([new(1, 1, [0, 200, 0, 255])], false, false), IsSelfLit = true }), Matrix4x4.CreateTranslation(0, y, 0), new([], [opacity]))],
        };

        ModelPose Particle(float y, uint color, bool takesLightColor = false, byte cover = 0) => new([], [1])
        {
            Sprites = [new(new(CreatePicture([80, 80, 80, cover]).Texture, takesLightColor), new(0, y, 0), new(2, 2), default, 0, color, 0, 0, 0)],
        };

        (int Blue, int Green, int Red) Draw(ModelMaterial material, ModelPose? pose = null, ModelTexture? lightmap = null)
        {
            var image = renderer.Draw(CreateWall(material, lightmap), new(light with { Particles = new(0.125f) }, Camera, 64, 32, new(0.2f), pose));
            Assert.Equal((64, 32), (image.Width, image.Height));
            Assert.Equal(51, image.Pixels[0]);
            var middle = (16 * 64 + 32) * 4;
            return (image.Pixels[middle], image.Pixels[middle + 1], image.Pixels[middle + 2]);
        }

        static ModelContent CreateWall(ModelMaterial material, ModelTexture? lightmap = null)
        {
            MeshVertex[] corners = [Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1)];
            return new("test", [new(new(corners, [0, 1, 2, 0, 2, 3], new SkinWeights[4]), material) { Lightmap = lightmap }], new(-1, 0, -1), new(1, 0, 1), []);
        }

        static MeshVertex Corner(float x, float z) => new(new(x, 0, z), -Vector3.UnitY, default, default, uint.MaxValue);
    }

    [Fact]
    public void Picture_shows_shadows_mirrors_water_and_sky()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Słońce świeci w dół pod kątem 45 stopni, a ściana w cieniu ma 0,125 · (1 − cos 45°) zamiast 0,125.
        var light = SceneLight.Default with { Light = new(0.125f), Ambient = new(0.125f), IncidentShadow = default, Pitch = 45, Yaw = 90 };
        var wall = new ModelMaterial { Texture = Flat(200, 0, 0) };
        using var renderer = new ModelRenderer();

        // Daszek przed ścianą i nad nią, poza środkiem obrazu.
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0)]));
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0), Wall(new(), -2, 2)]));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0), Wall(new() { CastsShadow = false }, -2, 2)]));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0), Wall(new(), -2, 2)], new ModelPose([], [1, 0.3f])));
        // Dziura w teksturze przepuszcza światło, a ruchoma część rzuca cień także przez dziurę.
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0), Wall(new() { Texture = Flat(9, 9, 9, 0), Alpha = MaterialAlpha.Test }, -2, 2)]));
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0), Wall(new() { Texture = Flat(9, 9, 9, 200), Alpha = MaterialAlpha.Test }, -2, 2)]));
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0), Wall(new() { Texture = Flat(9, 9, 9, 0), Alpha = MaterialAlpha.Test, IsDynamic = true }, -2, 2)]));
        // Cząsteczka rzuca cień swojego kształtu albo pełnego kwadratu. Czarna chmura zasłania całe światło, ale tylko w scenie.
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0)], Leaf(ParticleShadow.None, 200)));
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0)], Leaf(ParticleShadow.Shape, 200)));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0)], Leaf(ParticleShadow.Shape, 60)));
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0)], Leaf(ParticleShadow.Square, 60)));
        var cloudy = light with { Clouds = Flat(0, 0, 0) };
        Assert.Equal((29, 0, 0), Draw([Wall(wall, 0, 0)], light: cloudy, isScene: true));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0)], light: cloudy with { Clouds = Flat(255, 255, 255) }, isScene: true));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0)], light: cloudy));
        // Połysk w cieniu znika, a wzór tego materiału jeszcze raz przyciemnia ciemne miejsca: 29 · 4 · 3 · 0,0366.
        Assert.Equal((13, 0, 0), Draw([Wall(wall with { Gloss = Flat(255, 255, 255) }, 0, 0), Wall(new(), -2, 2)]));

        // W lustrze zwróconym do kamery widać ścianę kostki, która jest za kamerą.
        var room = light with { Environment = [.. Enumerable.Range(0, 6).Select(face => face == 4 ? Flat(0, 0, 200) : Flat(0, 200, 0))] };
        Assert.Equal((0, 0, 200), Draw([Wall(wall with { MetalMirror = 1 }, 0, 0)], light: room));
        Assert.Equal((100, 0, 0), Draw([Wall(wall with { MetalMirror = 1 }, 0, 0)]));
        Assert.Equal((100, 0, 0), Draw([Wall(wall with { DielMirror = 1 }, 0, 0)], light: room));
        Assert.InRange(Draw([Wall(wall with { MetalMirror = 0.5f, Alpha = MaterialAlpha.Transparent }, 0, 0)], light: room).Red, 99, 101);

        // Tafla odbija ścianę, która stoi za nią. Bez ściany odbija tło.
        var camera = Camera with { Pitch = -30 };
        var water = new ModelPart(CreateQuad(corner => new(corner, 0), Vector3.UnitZ), new()
        {
            Kind = MaterialKind.ReflectingWater, Alpha = MaterialAlpha.Overlay, DielMirror = 1, UsesVertexAlpha = true, Bump = Flat(255, 128, 128),
        });
        Assert.Equal((200, 0, 0), Draw([water, Wall(wall with { IsSelfLit = true }, 3, 1.75f)], camera: camera));
        Assert.Equal((51, 51, 51), Draw([water], camera: camera));

        // Na mapie przygody woda odbija tylko wirtualne niebo i kolor tła.
        Assert.Equal((51, 51, 51), Draw([water, Wall(wall with { IsSelfLit = true }, 3, 1.75f)], camera: camera, isScene: true, isMap: true));

        // Niebo jest za wszystkim, choć leży bliżej. Smuga za bronią jest rysowana razem z modelem.
        var sky = new ModelMaterial { Texture = Flat(0, 200, 0), Kind = MaterialKind.Sky, Alpha = MaterialAlpha.Overlay, CastsShadow = false };
        Assert.Equal((0, 200, 0), Draw([Wall(sky, -1, 0)]));
        Assert.Equal((100, 0, 0), Draw([Wall(wall, 0, 0), Wall(sky, -1, 0)]));
        var trail = wall with { IsSelfLit = true, CastsShadow = false };
        Assert.Equal((200, 0, 0), Draw([Wall(sky, 0, 0)], new([], [1]) { Trails = [Wall(trail, -1, 0)] }));

        (int Blue, int Green, int Red) Draw(ModelPart[] parts, ModelPose? pose = null, SceneLight? light = null, SceneCamera? camera = null, bool isScene = false, bool isMap = false)
        {
            var model = new ModelContent("test", parts, new(-1, 0, -1), new(1, 0, 1), []) { Scene = isScene ? new([], [], Camera, null) { IsMap = isMap } : null };
            var image = renderer.Draw(model, new(light ?? DefaultLight(), camera ?? Camera, 64, 32, new(0.2f), pose));
            var middle = (16 * 64 + 32) * 4;
            return (image.Pixels[middle], image.Pixels[middle + 1], image.Pixels[middle + 2]);
        }

        SceneLight DefaultLight() => light;

        static ModelPose Leaf(ParticleShadow shadow, byte cover) =>
            new([], [1]) { Sprites = [new ParticleSprite(CreatePicture([9, 9, 9, cover]), new(0, -2, 2), new(2, 2), default, 0, uint.MaxValue, 0, 0, 0) { Shadow = shadow }] };

        static ModelPart Wall(ModelMaterial material, float y, float z) => new(CreateQuad(corner => new(corner.X, y, z + corner.Y), -Vector3.UnitY), material);

        static MeshPart CreateQuad(Func<Vector2, Vector3> place, Vector3 normal) => new(
            [.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(place(corner), normal, default, default, uint.MaxValue))],
            [0, 1, 2, 0, 2, 3], []);

        static ModelTexture Flat(byte blue, byte green, byte red, byte cover = 255) => new([new(1, 1, [blue, green, red, cover])], false, false);
    }

    [Fact]
    public void Picture_of_a_scene_has_fog_lightmaps_and_a_sky_dome()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Ściana stoi 10 jednostek od kamery, w połowie mgły.
        var light = SceneLight.Default with { Ambient = new(0.125f), Pitch = 90, Yaw = 90, Fog = new(new(0, 0, 0.4f), 5, 15, 100, 200) };
        var wall = new ModelMaterial { Texture = Flat(200, 0, 0), IsSelfLit = true };
        using var renderer = new ModelRenderer();

        Assert.Equal((151, 0, 0), Draw([Wall(wall)], isScene: true));
        Assert.Equal((200, 0, 0), Draw([Wall(wall)], isScene: false));
        Assert.Equal((200, 0, 0), Draw([Wall(wall with { IsInFog = false })], isScene: true));
        // Tło sceny ma kolor mgły. Część, która dodaje kolor do tła, i cząsteczka tracą połowę jasności.
        Assert.Equal((102, 0, 0), Draw([], isScene: true));
        Assert.Equal((202, 0, 0), Draw([Wall(wall with { Alpha = MaterialAlpha.Transparent, IsAdditive = true })], isScene: true));
        ParticleSprite spark = new(new(CreatePicture([80, 80, 80, 0]).Texture, false), Vector3.Zero, new(2, 2), default, 0, 0xFFFF0000, 0, 0, 0);
        Assert.InRange(Draw([], isScene: true, new([], []) { Sprites = [spark] }).Red, 39, 41);

        // Gotowe światło zastępuje tło: 4 · 200 · (słońce 0, tło 0,125 + obraz 0,25 − tło 0,125).
        light = light with { Light = new(0.125f), Fog = null };
        Assert.InRange(Draw([Wall(new() { Texture = Flat(200, 0, 0) }) with { Lightmap = Flat(64, 64, 64) }], isScene: true).Blue, 200, 202);

        // Kopuła nieba jest za wszystkim i nie zasłania ściany.
        var sky = new ModelMaterial { Texture = Flat(0, 200, 0), Kind = MaterialKind.Sky, Alpha = MaterialAlpha.Overlay, CastsShadow = false };
        light = light with { SkyDome = new("sky", [new(CreateQuad(5), sky)], new(-9), new(9), []) };
        Assert.Equal((0, 200, 0), Draw([], isScene: true));
        Assert.Equal((200, 0, 0), Draw([Wall(wall)], isScene: true));

        // Odblask ze środka ekranu zakrywa ścianę, ale nie w podglądzie samego modelu.
        light = light with { SkyDome = null, SunFlares = new(90, 270, [new(new([new(64, 64, [.. Enumerable.Repeat<byte[]>([0, 0, 200, 255], 64 * 64).SelectMany(bytes => bytes)])], false, false), 1, 9, false)], null) };
        Assert.Equal((0, 0, 200), Draw([], isScene: true));
        Assert.Equal((200, 0, 0), Draw([Wall(wall) with { Mesh = CreateQuad(0) with { Indices = [0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3] } }], isScene: true));
        Assert.Equal((0, 0, 0), Draw([], isScene: false));

        (int Blue, int Green, int Red) Draw(ModelPart[] parts, bool isScene, ModelPose? pose = null)
        {
            var model = new ModelContent("test", parts, new(-1, 0, -1), new(1, 0, 1), []) { Scene = isScene ? new([], [], Camera, null) : null };
            var image = renderer.Draw(model, new(light, Camera, 64, 32, default, pose));
            var middle = (16 * 64 + 32) * 4;
            return (image.Pixels[middle], image.Pixels[middle + 1], image.Pixels[middle + 2]);
        }

        static ModelPart Wall(ModelMaterial material) => new(CreateQuad(0), material);

        static MeshPart CreateQuad(float y) => new(
            [.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(new(corner.X, y, corner.Y), -Vector3.UnitY, default, default, uint.MaxValue))],
            [0, 1, 2, 0, 2, 3], []);

        static ModelTexture Flat(byte blue, byte green, byte red) => new([new(1, 1, [blue, green, red, 255])], false, false);
    }

    [Fact]
    public void Outline_lies_only_around_the_object()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        // Ściana sięga od -1 do 1, a jej rogi są odchylone na boki, więc powłoki wychodzą poza nią.
        var wall = new ModelPart(new(
            [.. new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }.Select(corner => new MeshVertex(new(corner.X, 0, corner.Y), new(corner.X, 0, corner.Y), default, default, uint.MaxValue))],
            [0, 1, 2, 0, 2, 3], []), new() { Texture = new([new(1, 1, [200, 0, 0, 255])], false, false), IsSelfLit = true });
        var model = new ModelContent("test", [wall], new(-1, 0, -1), new(1, 0, 1), []);
        using var renderer = new ModelRenderer();

        var plain = Draw(model, false);
        var outlined = Draw(model, true);
        Assert.Equal(plain[32], outlined[32]); // sama ściana się nie zmienia
        Assert.True(outlined[37].Blue > plain[37].Blue + 20 && outlined[37].Blue > outlined[37].Green && outlined[37].Green > outlined[37].Red);
        Assert.Equal(plain[63], outlined[63]); // dalej obrysu już nie ma

        // W scenie obrys ma tylko to, czemu go nadano.
        var scene = model with { Parts = [], Scene = new([], [], Camera, null) { Props = [new(model, Matrix4x4.Identity)] } };
        Assert.Equal(Draw(scene, false), Draw(scene, true));
        scene = scene with { Scene = new([], [], Camera, null) { Props = [new(model, Matrix4x4.Identity) { Outline = new(0.5f, 0, 0, 0.5f) }] } };
        Assert.True(Draw(scene, true)[37].Red > Draw(scene, false)[37].Red + 20);

        (int Blue, int Green, int Red)[] Draw(ModelContent content, bool showsOutlines)
        {
            var image = renderer.Draw(content, new(SceneLight.Default, Camera, 64, 32, default) { ShowsOutlines = showsOutlines });
            return [.. Enumerable.Range(16 * 64, 64).Select(at => ((int)image.Pixels[at * 4], (int)image.Pixels[at * 4 + 1], (int)image.Pixels[at * 4 + 2]))];
        }
    }

    [Fact]
    public void Ghost_turn_goes_from_navy_to_sky_blue_with_a_glow()
    {
        var white = GhostTint.Apply(new(2, 2, [.. Enumerable.Repeat((byte)100, 16)]));
        // Jasność 1,2 · 100 razy barwa z ćwierci i z trzech czwartych wysokości, a do tego poświata (0,1; 0,1; 1) · 100.
        Assert.Equal([(byte)175, 49, 10, 100], white.Pixels[..4]);
        Assert.Equal([(byte)205, 79, 10, 100], white.Pixels[^4..]);

        // Poświata jasnego środka wychodzi na ciemne tło obok, ale nie sięga końca obrazu.
        var pixels = new byte[100 * 100 * 4];
        for (var i = 0; i < 100; i++)
            Array.Fill(pixels, (byte)255, (45 + i / 10 + (45 + i % 10) * 100) * 4, 4);
        var spot = GhostTint.Apply(new(100, 100, pixels)).Pixels;
        Assert.InRange(spot[(50 * 100 + 44) * 4], 60, 200);
        Assert.Equal(0, spot[50 * 100 * 4]);
    }

    /// <summary>Obrazek 4 na 4 w jednym kolorze: niebieski, zielony, czerwony, krycie.</summary>
    private static EffectPicture CreatePicture(byte[] color) => new(new([new(4, 4, [.. Enumerable.Repeat(color, 16).SelectMany(bytes => bytes)])], false, false), false);

    private static Vector2 Project(ViewTransform view, Vector3 point) => new Vector2(Row(view, 0, point), Row(view, 1, point)) / Row(view, 3, point);

    private static float Depth(ViewTransform view, Vector3 point) => Row(view, 2, point) / Row(view, 3, point);

    private static float Row(ViewTransform view, int row, Vector3 point) => Vector4.Dot(view.Rows[row], new(point, 1));
}
