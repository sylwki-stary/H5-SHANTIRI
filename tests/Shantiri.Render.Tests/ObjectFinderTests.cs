using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Models;
using Xunit;

namespace Shantiri.Render.Tests;

public class ObjectFinderTests
{
    // Kamera stoi w punkcie (0, -10, 0) i patrzy wzdłuż osi Y. Przy kącie 90 stopni brzeg obrazu leży tam 10 jednostek od środka.
    private static readonly SceneCamera Camera = new(default, 10, 0, 0, 90);

    private readonly SceneObject _near = Create(1), _far = Create(2);

    [Fact]
    public void Nearest_object_under_the_point_wins()
    {
        var scene = CreateScene(new(Wall(), Matrix4x4.CreateTranslation(0, 5, 0)) { Source = _far }, new(Wall(), Matrix4x4.Identity) { Source = _near });

        Assert.Same(_near, Find(scene, 0, 0));
        Assert.Same(_near, Find(scene, 0.09f, 0.09f));
        // Dalsza ściana jest większa: sięga 3 jednostek, czyli 0,2 połowy obrazu w odległości 15.
        Assert.Null(Find(scene, 0.21f, 0));
        Assert.Null(Find(CreateScene(), 0, 0));
        // Szeroki obraz pokazuje po bokach więcej, więc ten sam przedmiot jest bliżej środka.
        Assert.Null(Find(scene, 0.09f, 0, aspect: 4));
    }

    [Fact]
    public void Part_and_triangle_of_a_single_model_can_be_found()
    {
        var (near, far) = (Wall().Parts[0], Move(Wall().Parts[0], 5));
        var model = Wall() with { Parts = [far, near] };

        var hit = ObjectFinder.Find(model, Camera, null, new(0.05f, -0.05f), 1)!.Value;
        Assert.Equal((1, 0), (hit.Part, hit.Triangle));
        Assert.Equal(1, hit.Share.X + hit.Share.Y + hit.Share.Z, 1e-4f);
        Assert.Equal(1, ObjectFinder.Find(model, Camera, null, new(-0.05f, 0.05f), 1)?.Triangle);
        Assert.Null(ObjectFinder.Find(model, Camera, null, new(0.5f, 0), 1));
        // Część, którą klip chowa, niczego nie zasłania.
        Assert.Equal(0, ObjectFinder.Find(model, Camera, new([], [1, 0]), new(0.01f, 0), 1)?.Part);
    }

    private static ModelPart Move(ModelPart part, float y) =>
        part with { Mesh = part.Mesh with { Vertices = [.. part.Mesh.Vertices.Select(vertex => vertex with { Position = vertex.Position + new Vector3(0, y, 0) })] } };

    [Fact]
    public void Size_turn_and_side_of_the_wall_matter()
    {
        var place = Matrix4x4.CreateScale(3) * Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateTranslation(4, 0, 0);
        Assert.Same(_near, Find(CreateScene(new PlacedModel(Wall(), place) { Source = _near }), 0.4f, 0.2f));
        Assert.Null(Find(CreateScene(new PlacedModel(Wall(), place) { Source = _near }), 0.05f, 0.2f));

        // Tyłu jednostronnej ściany nie widać.
        var back = Matrix4x4.CreateRotationZ(MathF.PI);
        Assert.Null(Find(CreateScene(new PlacedModel(Wall(), back) { Source = _near }), 0, 0));
        Assert.Same(_near, Find(CreateScene(new PlacedModel(Wall(new() { IsTwoSided = true }), back) { Source = _near }), 0, 0));
    }

    [Fact]
    public void Holes_in_the_texture_show_what_is_behind()
    {
        // Lewa połowa tekstury jest pusta.
        var texture = new ModelTexture([new(2, 1, [0, 0, 0, 0, 0, 0, 0, 255])], false, false);
        SceneContent Create(MaterialAlpha alpha) => CreateScene(new(Wall(new() { Alpha = alpha, Texture = texture }), Matrix4x4.Identity) { Source = _near },
            new(Wall(), Matrix4x4.CreateScale(3) * Matrix4x4.CreateTranslation(0, 5, 0)) { Source = _far });

        Assert.Same(_far, Find(Create(MaterialAlpha.Test), -0.05f, 0));
        Assert.Same(_near, Find(Create(MaterialAlpha.Test), 0.05f, 0));
        Assert.Same(_near, Find(Create(MaterialAlpha.Opaque), -0.05f, 0));
    }

    [Fact]
    public void Ground_hides_what_is_behind_and_water_does_not()
    {
        PlacedModel[] Create(ModelMaterial cover) => [new(Wall(cover), Matrix4x4.Identity), new(Wall(), Matrix4x4.CreateTranslation(0, 5, 0)) { Source = _far }];

        Assert.Null(Find(CreateScene(Create(new() { Alpha = MaterialAlpha.OverlayWithDepth })), 0, 0));
        Assert.Same(_far, Find(CreateScene(Create(new() { Alpha = MaterialAlpha.Overlay, Kind = MaterialKind.AnimatedWater })), 0, 0));
    }

    [Fact]
    public void Moving_model_is_found_where_it_is_now()
    {
        var wall = Wall();
        var skinned = wall with { Parts = [wall.Parts[0] with { Mesh = wall.Parts[0].Mesh with { Skin = [.. Enumerable.Repeat(new SkinWeights(Vector4.UnitX, 255, 0), 4)] } }] };
        var scene = CreateScene() with { Actors = [new(skinned, null) { Source = _near }] };
        ModelPose Pose(float opacity) => new([], []) { Models = [new(skinned, Matrix4x4.CreateTranslation(3, 0, 0), new([Matrix4x4.CreateTranslation(1.5f, 0, 0)], [opacity])) { Source = _near }] };

        Assert.Same(_near, Find(scene, 0, 0));
        Assert.Null(Find(scene, 0, 0, Pose(1)));
        Assert.Same(_near, Find(scene, 0.45f, 0, Pose(1)));
        Assert.Null(Find(scene, 0.45f, 0, Pose(0)));
    }

    [Fact]
    public void Objects_without_a_model_are_found_at_their_place()
    {
        var camera = Camera with { Pitch = -90 };
        var ground = Wall().Parts[0] with { Mesh = Floor(4), Material = new() { Alpha = MaterialAlpha.OverlayWithDepth } };
        var patch = ground with { Mesh = Floor(1) };
        var scene = CreateScene(new PlacedModel(new("", [ground], new(-4, -4, 0), new(4, 4, 0), []), Matrix4x4.Identity)) with
        {
            Marks = [new(_near, new(3, 3, 0), []), new(_far, default, [patch])],
        };

        SceneObject? Look(float x, float y) => ObjectFinder.Find(scene, camera, null, new(x / 10, y / 10), 1);
        Assert.Same(_near, Look(3.3f, 3.3f));
        Assert.Same(_far, Look(0.5f, -0.5f));
        Assert.Null(Look(2, -2));
    }

    [Fact]
    public void Chosen_object_has_an_outline_without_the_others()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Direct3D 9 jest tylko w Windows.");
        using var renderer = new ModelRenderer();
        var scene = CreateScene(new(Wall(), Matrix4x4.CreateTranslation(-4, 0, 0)) { Source = _near }, new(Wall(), Matrix4x4.CreateTranslation(4, 0, 0)) { Source = _far });
        var model = new ModelContent("", [], new(-5), new(5), []) { Scene = scene };

        int Count(SceneObject? chosen, bool isLeft)
        {
            var image = renderer.Draw(model, new(SceneLight.Default, Camera, 64, 64, default) { Chosen = chosen });
            return Enumerable.Range(0, 64 * 64).Count(i => i % 64 < 32 == isLeft && image.Pixels[i * 4 + 2] > image.Pixels[i * 4] + 20);
        }

        Assert.Equal((0, 0), (Count(null, true), Count(null, false)));
        Assert.True(Count(_near, true) > 0);
        Assert.Equal(0, Count(_near, false));
    }

    private static SceneObject? Find(SceneContent scene, float x, float y, ModelPose? pose = null, float aspect = 1) => ObjectFinder.Find(scene, Camera, pose, new(x, y), aspect);

    private static SceneObject Create(int number) => new(number, new("Item", "", []));

    private static SceneContent CreateScene(params PlacedModel[] props) => new([], [], Camera, null) { Props = props };

    /// <summary>Kwadrat o boku 2, zwrócony do kamery.</summary>
    private static ModelContent Wall(ModelMaterial? material = null) => new("", [new(new(
        [Vertex(-1, -1), Vertex(1, -1), Vertex(1, 1), Vertex(-1, 1)], [0, 1, 2, 0, 2, 3], []), material ?? new())], new(-1, 0, -1), new(1, 0, 1), []);

    private static MeshVertex Vertex(float x, float z) => new(new(x, 0, z), -Vector3.UnitY, new((x + 1) / 2, (1 - z) / 2), default, uint.MaxValue);

    private static MeshPart Floor(float half) => new([.. new Vector2[] { new(-half, -half), new(half, -half), new(half, half), new(-half, half) }
        .Select(place => new MeshVertex(new(place, 0), Vector3.UnitZ, default, default, uint.MaxValue))], [0, 1, 2, 0, 2, 3], []);
}
