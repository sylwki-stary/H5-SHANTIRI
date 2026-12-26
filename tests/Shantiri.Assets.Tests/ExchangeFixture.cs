using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

/// <summary>Mała gra z postacią, która ma dwie kości, dwie siatki, dwie tekstury i jedną animację. Wszystko powstaje w kodzie.</summary>
internal sealed class ExchangeFixture : IDisposable
{
    public const string Hero = "Units/Hero.(Character).xdb", Twin = "Units/Twin.(Character).xdb", Model = "Units/Hero.(Model).xdb", Set = "Units/Hero.(AnimSet).xdb";
    public const string Geometry = "bin/Geometries/" + Id + "1", Skeleton = "bin/Skeletons/" + Id + "2", Clip = "bin/Animations/" + Id + "3";
    private const string Id = "00000000-0000-0000-0000-00000000000";

    public GameFixture Game { get; } = new();
    public ModelExchange Exchange { get; } = new(new LinearAnimator(), file => file is [1, 2, 3] ? Paint(16, 16, 40, 50, 60) : throw new InvalidDataException());
    public string File => System.IO.Path.Combine(Game.Path, "Modele", "Hero.glb");
    public string Mod => System.IO.Path.Combine(Game.Path, "UserMODs", "Test.h5u");

    public static ClipContent Move { get; } = CreateClip("move", 1);

    public ExchangeFixture()
    {
        foreach (var name in new[] { Hero, Twin })
            AddText(name, "<Character><Model href=\"Hero.(Model).xdb#xpointer(/Model)\"/><ArenaAnimSet href=\"Hero.(AnimSet).xdb#xpointer(/AnimSet)\"/></Character>");
        AddText(Model, $"""
            <Model ObjectRecordID="5"><Materials>
              <Item href="#n:inline(Material)" id="cloth"><Material><Texture href="Cloth.xdb#xpointer(/Texture)"/><Nieznane>ąę</Nieznane></Material></Item>
              <Item href="Rock.(Material).xdb#xpointer(/Material)"/>
            </Materials>
            <Geometry href="#n:inline(Geometry)" id="mesh"><Geometry><uid>{Id}1</uid><NumMeshes>2</NumMeshes>
              <MaterialQuantities><Item>1</Item><Item>1</Item></MaterialQuantities><MeshNames><Item>Body</Item><Item>Stone</Item></MeshNames>
              <MeshAnimated><Item>true</Item><Item>false</Item></MeshAnimated><Size><x>4</x><y>1</y><z>2</z></Size></Geometry></Geometry>
            <Skeleton href="#n:inline(Skeleton)" id="bones"><Skeleton><uid>{Id}2</uid></Skeleton></Skeleton></Model>
            """);
        AddText("Units/Rock.(Material).xdb", "<Material><Texture href=\"Rock.xdb#xpointer(/Texture)\"/></Material>");
        AddText(Set, "<AnimSet><animations>\r\n  <Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item>\r\n</animations></AnimSet>");
        AddText("Units/Anims/move.xdb", $"<BasicSkelAnim><uid>{Id}3</uid></BasicSkelAnim>");
        foreach (var (name, image) in new[] { ("Cloth", Paint(16, 16, 200, 40, 40)), ("Rock", Paint(32, 16, 90, 90, 90)) })
        {
            AddText($"Units/{name}.xdb", $"<Texture><DestName href=\"{name}.dds\"/><Width>{image.Width}</Width><Height>{image.Height}</Height></Texture>");
            Game.AddLoose($"Units/{name}.dds", DdsWriter.Write(image, DdsFormat.Dxt1));
        }

        var body = PartBuilder.Build(CreateBox("Body", 0, new(0, 0, 1), new(1, 1, 2), z => z > 1 ? [new(1, 0.75f), new(0, 0.25f)] : [new(0, 1)]), [], [.. Enumerable.Repeat(-1, 36)], true, out _);
        var stone = PartBuilder.Build(CreateBox("Stone", 1, new(3, 0, 0.5f), Vector3.One, _ => []), [], [.. Enumerable.Repeat(-1, 36)], false, out _);
        Game.AddLoose(Geometry, GeometryWriter.Write(Envelope(Block(2, [])), new Dictionary<(int, int), GamePart>(), [body, stone]));
        Game.AddLoose(Skeleton, GrannyWriter.WriteSkeleton(null, new("Hero",
        [
            new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity),
            new("Arm", 0, Place(0, 0, 1), Matrix4x4.CreateTranslation(0, 0, -1)),
        ])));
        Game.AddLoose(Clip, GrannyWriter.WriteClip(null, Move, "Root"));
    }

    public IResourceLibrary Load() => Game.Load().WithLinks(TestContext.Current.CancellationToken);

    public ExportSummary Export(string path = Hero)
    {
        var library = Load();
        return Exchange.Export(library, library.GetFile(path)!, File);
    }

    /// <summary>Robi to, co edytor: czyta plik .glb, zmienia scenę i zapisuje pod tą samą nazwą.</summary>
    public void Edit(Func<GltfScene, GltfScene> edit) => System.IO.File.WriteAllBytes(File, GltfWriter.Write(edit(GltfReader.Read(System.IO.File.ReadAllBytes(File)))));

    public ModelImport Import(params (string Question, int Answer)[] answers) => Import(Hero, answers);

    public ModelImport Import(string path, params (string Question, int Answer)[] answers)
    {
        var library = Load();
        return Exchange.Import(library, library.GetFile(path)!, File, answers.ToDictionary(answer => answer.Question, answer => answer.Answer));
    }

    /// <summary>Wczytuje grę jeszcze raz, razem z modem, i czyta z niej model.</summary>
    public (IResourceLibrary Library, ModelContent Content) Open(string path)
    {
        var library = Load();
        return (library, Read(library, path));
    }

    public static ModelContent Read(IResourceLibrary library, string path) => library.ReadModel(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!))!;

    public void AddText(string path, string text) => Game.AddLoose(path, Encoding.UTF8.GetBytes(text));

    public static TextureImage Paint(int width, int height, byte red, byte green, byte blue, byte alpha = 255) =>
        new(width, height, [.. Enumerable.Range(0, width * height).SelectMany(_ => new[] { blue, green, red, alpha })]);

    /// <summary>Prostopadłościan z osobnymi ścianami, żeby normalne były ostre.</summary>
    public static ImportedPart CreateBox(string name, int material, Vector3 center, Vector3 size, Func<float, GltfInfluence[]> getSkin)
    {
        var (vertices, indices) = (new List<ImportedVertex>(), new List<int>());
        foreach (var normal in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var right = Math.Abs(normal.Z) > 0 ? Vector3.UnitX : Vector3.Cross(Vector3.UnitZ, normal);
            var up = Vector3.Cross(normal, right);
            indices.AddRange(new[] { 0, 1, 2, 0, 2, 3 }.Select(corner => vertices.Count + corner));
            foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
            {
                var place = center + (normal + right * (2 * x - 1) + up * (2 * y - 1)) * size / 2;
                vertices.Add(new(place, normal, new(x, y), Vector2.Zero, getSkin(place.Z)));
            }
        }
        return new(name, name, material, [.. vertices], [.. indices], true, false);
    }

    /// <summary>Ręka obraca się o pół radiana i wraca.</summary>
    public static ClipContent CreateClip(string name, float duration)
    {
        float[] knots = [.. Enumerable.Range(0, 11).Select(i => i * duration / 10)];
        return new(name, duration, duration / 10, [new("Arm", new(0, [], [0, 0, 1]),
            new(1, knots, [.. knots.SelectMany(time => ToFloats(Turn(MathF.Sin(time / duration * MathF.PI) / 2)))]), new(0, [], []))], [], []);
    }

    public static Quaternion Turn(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);

    private static float[] ToFloats(Quaternion turn) => [turn.X, turn.Y, turn.Z, turn.W];

    public static BoneTransform Place(float x, float y, float z) => new(new(x, y, z), Quaternion.Identity, Matrix4x4.Identity);

    public void Dispose() => Game.Dispose();

    /// <summary>Moduł Assets nie zna modułu Animation, a do tych klipów wystarczy łączenie klatek prostą.</summary>
    internal sealed class LinearAnimator : IAnimator
    {
        public ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed = 0) => new([], []);

        public ModelPose GetPose(IReadOnlyList<BattleActor> actors, float seconds) => throw new NotSupportedException();

        public BoneTransform GetTransform(ClipContent clip, BoneTrack track, float time)
        {
            var (position, rotation, scale) = (Read(track.Position, 3, time), Read(track.Rotation, 4, time), Read(track.Scale, 9, time));
            return new(position is null ? Vector3.Zero : new(position), rotation is null ? Quaternion.Identity : Quaternion.Normalize(new(rotation[0], rotation[1], rotation[2], rotation[3])),
                scale is null ? Matrix4x4.Identity : BoneTransform.CreateScale(scale));
        }

        private static float[]? Read(MotionCurve curve, int size, float time)
        {
            if (curve.Points.Length == 0)
                return null;
            var next = Math.Max(1, Array.FindIndex(curve.Knots, knot => knot >= time));
            if (curve.Knots.Length < 2)
                return curve.Points[..size];
            var part = Math.Clamp((time - curve.Knots[next - 1]) / (curve.Knots[next] - curve.Knots[next - 1]), 0, 1);
            return [.. Enumerable.Range(0, size).Select(i => float.Lerp(curve.Points[(next - 1) * size + i], curve.Points[next * size + i], part))];
        }
    }
}
