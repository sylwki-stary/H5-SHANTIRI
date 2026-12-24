using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Modele, jakie są w pełnej grze, a które po eksporcie i imporcie wracały inne. Tu powstają w kodzie.</summary>
public sealed class ExchangeBoneTests : IDisposable
{
    private readonly ExchangeFixture _game = new();

    public void Dispose() => _game.Dispose();

    /// <summary>Szkielety, w których poza łączenia z siatką jest inna niż spoczynkowa albo ma nietypową skalę.</summary>
    public static TheoryData<string> Skeletons => ["skala", "poza", "odbicie", "ściśnięta", "nierówna", "ukryta"];

    [Theory]
    [MemberData(nameof(Skeletons))]
    public void Unusual_skeleton_comes_back_unchanged(string kind)
    {
        SetSkeleton(kind);
        AssertRoundTrip();
        _game.Export();
        AssertUnchanged(_game.Import());
    }

    [Theory]
    [MemberData(nameof(Skeletons))]
    public void Unusual_skeleton_survives_the_bind_pose_of_blender(string kind)
    {
        SetSkeleton(kind);
        _game.Export();
        _game.Edit(RemoveBindScale);
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void Edit_after_the_bind_pose_of_blender_lands_in_the_right_place()
    {
        SetSkeleton("skala");
        var before = Read(_game.Load(), Hero).Parts[0].Mesh.Vertices;
        _game.Export();
        _game.Edit(RemoveBindScale);
        // Wierzchołki związane tylko z kością główną leżą w pliku dalej, bo Blender zgubił jej skalę 0,97.
        _game.Edit(scene => scene with
        {
            Meshes = [.. scene.Meshes.Select(mesh => mesh with
            {
                Primitives = [.. mesh.Primitives.Select(part => part.Skin.Length == 0 ? part : part with
                {
                    Positions = [.. part.Positions.Select((place, i) => part.Skin[i].Count(influence => influence.Weight > 0) == 1 ? place + new Vector3(1 / 0.97f, 0, 0) : place)],
                })],
            })],
        });
        var import = _game.Import();

        Assert.Equal(["Body"], Changed(import));
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);
        var after = _game.Open(Hero).Content.Parts[0].Mesh.Vertices;
        foreach (var vertex in before)
            Assert.Contains(after, found => Vector3.Distance(found.Position, vertex.Position + new Vector3(vertex.Position.Z > 1 ? 0 : 1, 0, 0)) < 1e-3f);
    }

    [Fact]
    public void Clip_without_motion_keeps_its_length()
    {
        SetClip(new("move", 2, 0.1f, [new("Arm", new(0, [], [0, 0, 1]), new(0, [], [0, 0, 0, 1]), new(0, [], []))], [], []));
        AssertRoundTrip();
        _game.Export();
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void Pose_instead_of_motion_does_not_shorten_the_clip()
    {
        _game.Export();
        _game.Edit(scene => scene with
        {
            Animations = [.. scene.Animations.Select(animation => animation with { Tracks = [.. animation.Tracks.Select(track => new GltfTrack(track.Node, Cut(track.Position), Cut(track.Rotation), Cut(track.Scale)))] })],
        });
        var import = _game.Import();

        Assert.Equal(["move"], Changed(import));
        Assert.Contains("Arm", Assert.Single(import.Changes, change => change.State == ModelChangeState.Changed).Details, StringComparison.Ordinal);

        static GltfChannel? Cut(GltfChannel? channel) => channel is null ? null : new([0], [channel.Values[0]]);
    }

    [Fact]
    public void Mesh_with_a_bone_beyond_the_skeleton_comes_back_unchanged()
    {
        var body = PartBuilder.Build(CreateBox("Body", 0, new(0, 0, 1), new(1, 1, 2), z => z > 1 ? [new(7, 1)] : [new(0, 1)]), [], [.. Enumerable.Repeat(-1, 36)], true, out _);
        var stone = PartBuilder.Build(CreateBox("Stone", 1, new(3, 0, 0.5f), Vector3.One, _ => []), [], [.. Enumerable.Repeat(-1, 36)], false, out _);
        _game.Game.AddLoose(ExchangeFixture.Geometry, GeometryWriter.Write(ContentTests.Envelope(ContentTests.Block(2, [])), new Dictionary<(int, int), GamePart>(), [body, stone]));
        AssertRoundTrip();
        _game.Export();
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void File_with_a_bone_beyond_its_skeleton_is_refused()
    {
        _game.Export();
        _game.Edit(scene => scene with { Skins = [.. scene.Skins.Select(skin => new GltfSkin(skin.Joints[..1], skin.InverseBind[..1]))] });
        Assert.Contains("wskazuje kość", Assert.Throws<InvalidDataException>(() => _game.Import()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mesh_with_weights_and_no_skeleton_comes_back_unchanged()
    {
        var text = File.ReadAllText(Path.Combine(_game.Game.Path, "data", ExchangeFixture.Model));
        _game.AddText(ExchangeFixture.Model, text[..text.IndexOf("<Skeleton", StringComparison.Ordinal)] + "</Model>");
        AssertRoundTrip();
        _game.Export();
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void Texture_with_unusual_sides_changes_only_after_an_edit()
    {
        _game.AddText("Units/Cloth.xdb", "<Texture><DestName href=\"Cloth.dds\"/><Width>10</Width><Height>10</Height></Texture>");
        _game.Game.AddLoose("Units/Cloth.dds", DdsWriter.Write(Paint(10, 10, 200, 40, 40), DdsFormat.Argb8888));
        AssertRoundTrip();
        _game.Export();
        AssertUnchanged(_game.Import());

        _game.Edit(scene => scene with { Images = [.. scene.Images.Select(image => image.Name == "Cloth" ? image with { File = PngFile.Write(Paint(10, 10, 10, 200, 10)) } : image)] });
        var import = _game.Import();
        Assert.Equal(["Cloth"], Changed(import));
        Assert.Single(import.Notes, note => note.Text.Contains("potęgi dwójki", StringComparison.Ordinal));
    }

    [Fact]
    public void Points_far_apart_are_found_quickly()
    {
        var index = new PointIndex([Vector3.Zero, Vector3.UnitX, new(1e11f, -2e11f, 0), new(3e11f, 0, 1e5f)]);
        Assert.Equal([0, 1], index.Find(Vector3.Zero, 2).Order());
        Assert.Empty(index.Find(new(-5e12f), 1));
        Assert.Equal(3, index.FindNearest(new(1e13f, 0, 0)));
        Assert.Equal(1, index.FindNearest(new(2, 0, 0)));
    }

    private static string[] Changed(ModelImport import) => [.. import.Changes.Where(change => change.State != ModelChangeState.Same).Select(change => change.Name)];

    private static void AssertUnchanged(ModelImport import)
    {
        Assert.All(import.Changes, change => Assert.Equal((change.Name, ModelChangeState.Same, ""), (change.Name, change.State, change.Details)));
        Assert.Empty(import.Notes);
        Assert.Empty(import.Files);
        Assert.Empty(import.Questions);
    }

    /// <summary>To samo, co na całej grze robi CHECK_GAME.cmd.</summary>
    private void AssertRoundTrip()
    {
        var library = _game.Load();
        Assert.Empty(_game.Exchange.FindLosses(library, library.GetFile(Hero)!, _ => true)!);
    }

    private void SetClip(ClipContent clip) => _game.Game.AddLoose(ExchangeFixture.Clip, GrannyWriter.WriteClip(null, clip, "Root"));

    private void SetSkeleton(string kind)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f);
        var up = new Vector3(0, 0, 1);
        // Miejsca kości w chwili łączenia z siatką, a po nich spoczynkowe.
        var (root, arm, rootRest, armRest) = kind switch
        {
            "skala" => (Join(new(0, 0, 0.2f), Quaternion.Identity, new(0.97f)), Join(up, Quaternion.Identity, Vector3.One), Rest(new(0, 0, 0.2f), Quaternion.Identity, new(0.97f)), Rest(up, Quaternion.Identity, Vector3.One)),
            "poza" => (Join(default, Quaternion.Identity, new(0.97f)), Join(up, turn, Vector3.One), Rest(new(0.5f, 0, 0.4f), turn, new(0.97f)), Rest(up, Quaternion.Identity, Vector3.One)),
            "odbicie" => (Matrix4x4.Identity, Join(up, turn, new(-1, 1, 1)), Rest(default, Quaternion.Identity, Vector3.One), Rest(up, turn, new(-1, 1, 1))),
            "ściśnięta" => (Matrix4x4.Identity, Join(up, turn, new(1e-12f, 1, 1)), Rest(default, Quaternion.Identity, Vector3.One), Rest(up, turn, new(1e-12f, 1, 1))),
            "nierówna" => (Matrix4x4.Identity, Join(up, turn, new(0.4f, 5, 5)), Rest(default, Quaternion.Identity, Vector3.One), Rest(up, turn, new(0.4f, 5, 5))),
            _ => (Matrix4x4.Identity, Join(up, turn, Vector3.One), Rest(default, Quaternion.Identity, Vector3.One), Rest(up, turn, Vector3.One)),
        };
        _game.Game.AddLoose(ExchangeFixture.Skeleton, GrannyWriter.WriteSkeleton(null, new("Hero",
            [new("Root", -1, rootRest, ExchangeAxes.Invert(root)), new("Arm", 0, armRest, ExchangeAxes.Invert(arm * root))])));

        // Ręka się obraca, a jej skala rośnie od spoczynkowej. Ukryta znika razem z kością główną w połowie klipu.
        float[] times = [.. Enumerable.Range(0, 11).Select(i => i / 10f)];
        var scale = new Vector3(armRest.Scale.M11, armRest.Scale.M22, armRest.Scale.M33);
        var tracks = new List<BoneTrack>
        {
            new("Arm", new(0, [], [0, 0, 1]), new(1, times, [.. times.SelectMany(time => ToFloats(armRest.Rotation * Turn(time / 2)))]),
                new(1, times, [.. times.SelectMany(time => ToScale(scale * (1 + time)))])),
        };
        if (kind == "ukryta")
            tracks.Add(new("Root", new(0, [], [0, 0, 0]), new(0, [], [0, 0, 0, 1]), new(1, times, [.. times.SelectMany(time => ToScale(new(time > 0.45f ? 0 : 1)))])));
        SetClip(new("move", 1, 0.1f, tracks, [], []));

        static Matrix4x4 Join(Vector3 position, Quaternion rotation, Vector3 scale) => Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        static BoneTransform Rest(Vector3 position, Quaternion rotation, Vector3 scale) => new(position, rotation, Matrix4x4.CreateScale(scale));
        static float[] ToFloats(Quaternion turn) => [turn.X, turn.Y, turn.Z, turn.W];
        static float[] ToScale(Vector3 scale) => [scale.X, 0, 0, 0, scale.Y, 0, 0, 0, scale.Z];
    }

    /// <summary>
    /// Robi to, co import w Blenderze: kość główna łączy się z siatką w pozie spoczynkowej, pozostałe bez skali, a siatka przelicza się na tę pozę.
    /// Sprawdzone na jego kodzie (io_scene_gltf2: skin_into_bind_pose) i na plikach, które zapisał.
    /// </summary>
    private static GltfScene RemoveBindScale(GltfScene scene)
    {
        var skin = Assert.Single(scene.Skins);
        var places = skin.InverseBind.Select(ExchangeAxes.Invert).ToArray();
        var bones = new Dictionary<int, Matrix4x4>();
        foreach (var index in Enumerable.Range(0, skin.Joints.Length).OrderBy(index => Depth(skin.Joints[index])))
        {
            var node = skin.Joints[index];
            var parent = Array.IndexOf(skin.Joints, scene.Nodes[node].Parent);
            var local = ExchangeAxes.Split(parent < 0 ? World(node) : places[index] * skin.InverseBind[parent], out _);
            if (local.Scale.X < 0) // Odbicie jednej osi razem z obrotem to odwrócenie wszystkich.
                local = local with { Rotation = Quaternion.Normalize(local.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI)) };
            bones[index] = Matrix4x4.CreateFromQuaternion(local.Rotation) * Matrix4x4.CreateTranslation(local.Position) * (parent < 0 ? Matrix4x4.Identity : bones[parent]);
        }
        Matrix4x4[] moves = [.. skin.Joints.Select((_, index) => skin.InverseBind[index] * bones[index])];
        return scene with
        {
            Skins = [skin with { InverseBind = [.. skin.Joints.Select((_, index) => ExchangeAxes.Invert(bones[index]))] }],
            Meshes = [.. scene.Meshes.Select(mesh => mesh with { Primitives = [.. mesh.Primitives.Select(part => part.Skin.Length == 0 ? part : Move(part))] })],
        };

        GltfPrimitive Move(GltfPrimitive part)
        {
            Matrix4x4[] blended = [.. part.Skin.Select(influences => influences.Aggregate(new Matrix4x4(), (sum, influence) => sum + moves[influence.Joint] * influence.Weight))];
            return part with
            {
                Positions = [.. part.Positions.Select((place, i) => Vector3.Transform(place, blended[i]))],
                Normals = [.. part.Normals.Select((normal, i) => Vector3.Normalize(Vector3.TransformNormal(normal, blended[i])))],
            };
        }

        int Depth(int node) => node < 0 ? 0 : 1 + Depth(scene.Nodes[node].Parent);
        Matrix4x4 World(int node) => node < 0 ? Matrix4x4.Identity : scene.Nodes[node].Local.ToMatrix() * World(scene.Nodes[node].Parent);
    }
}
