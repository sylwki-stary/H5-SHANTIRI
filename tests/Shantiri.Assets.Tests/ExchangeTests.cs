using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Droga modelu z gry do edytora i z powrotem. Edytor udaje tu zmiana sceny w pliku .glb.</summary>
public sealed class ExchangeTests : IDisposable
{
    private const string Copies = "Shantiri/Units/Hero.(Character)/";

    private readonly ExchangeFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Model_without_edits_comes_back_the_same()
    {
        var summary = _game.Export();
        var import = _game.Import();

        Assert.Equal((2, 2, 2, 1), (summary.Parts, summary.Textures, summary.Bones, summary.Animations));
        Assert.Empty(summary.Notes);
        Assert.Equal([(ModelChangeKind.Part, "Body"), (ModelChangeKind.Part, "Stone"), (ModelChangeKind.Texture, "Cloth"), (ModelChangeKind.Texture, "Rock"), (ModelChangeKind.Animation, "move")],
            import.Changes.Select(change => (change.Kind, change.Name)));
        AssertUnchanged(import);
        Assert.False(import.CanSave);
    }

    [Fact]
    public void Check_of_the_whole_game_tries_each_mesh_and_animation_once()
    {
        var library = _game.Load();
        var known = new HashSet<string>();

        Assert.Empty(_game.Exchange.FindLosses(library, library.GetFile(Hero)!, known.Add)!);
        Assert.Null(_game.Exchange.FindLosses(library, library.GetFile(Twin)!, known.Add));
        var result = new GameCheck(library, null, new LinearAnimator(), _game.Exchange).Run(cancellation: TestContext.Current.CancellationToken);
        Assert.InRange(result.Exchanges, 1, 2); // Pliki są sprawdzane równolegle, więc siatkę i animację może wziąć inna postać.
        Assert.DoesNotContain(result.Findings, finding => finding.Kind == GameCheckKind.Failure);
    }

    [Fact]
    public void Editor_habits_are_not_changes()
    {
        _game.Export();
        // Numery po kropce dodaje Blender, a cały model dwa razy większy zapisuje się po zatwierdzeniu skali.
        _game.Edit(scene => scene with
        {
            Nodes = [.. scene.Nodes.Select(node => node with { Name = node.Name + ".001", Local = node.Local with { Position = node.Local.Position * 2 } })],
            Materials = [.. scene.Materials.Select(material => material with { Name = material.Name + ".002" })],
            Meshes = [.. scene.Meshes.Select(mesh => mesh with { Primitives = [.. mesh.Primitives.Select(part => part with { Positions = [.. part.Positions.Select(place => place * 2)] })] })],
            Skins = [.. scene.Skins.Select(skin => skin with { InverseBind = [.. skin.InverseBind.Select(matrix => matrix with { Translation = matrix.Translation * 2 })] })],
            Animations = [.. scene.Animations.Select(animation => animation with
            {
                Tracks = [.. animation.Tracks.Select(track => track with { Position = track.Position is { } moves ? moves with { Values = [.. moves.Values.Select(value => value * 2)] } : null })],
            })],
        });

        var import = _game.Import();

        Assert.All(import.Changes, change => Assert.Equal(ModelChangeState.Same, change.State));
        Assert.Empty(import.Files);
        Assert.Equal("Model w pliku jest 2 razy większy. W grze ma rozmiar szkieletu, więc program go przeliczył.", Assert.Single(import.Notes).Text);
    }

    [Fact]
    public void Moved_vertex_changes_only_its_part()
    {
        _game.Export();
        EditPart("Body", part => part with { Positions = [.. part.Positions.Select(place => place.Y > 1.99f ? place + Vector3.UnitY : place)] });

        var import = _game.Import();

        Assert.Equal(["Body"], Changed(import));
        // Większa siatka ma nowe wymiary w obiekcie Geometry, a on jest zapisany w pliku modelu.
        Assert.Equal([ExchangeFixture.Geometry, Model], import.Files.Keys.Order());
        Assert.Contains("<Size><x>4</x><y>1</y><z>3</z></Size>", ReadText(import, Model), StringComparison.Ordinal);
        Assert.Contains("<Nieznane>ąę</Nieznane>", ReadText(import, Model), StringComparison.Ordinal);
        var (before, after) = (Read(import.Original, Hero), Read(import.Library, Hero));
        Assert.Equal((2f, 3f), (Top(before.Parts[0]), Top(after.Parts[0])));
        Assert.Equal(before.Parts[1].Mesh.Vertices, after.Parts[1].Mesh.Vertices);
        // Wagi przeszły razem z wierzchołkami.
        Assert.Contains(after.Parts[0].Mesh.Skin, skin => skin.Position == new Vector4(0.75f, 0.25f, 0, 0) && skin.Bones == 0x01010001);
        Assert.Equal([Twin], import.Users);

        static float Top(ModelPart part) => part.Mesh.Vertices.Max(vertex => vertex.Position.Z);
    }

    [Fact]
    public void New_part_brings_its_material_and_gets_the_nearest_bone()
    {
        _game.Export();
        AddHat();

        var import = _game.Import();
        var hat = Read(import.Library, Hero).Parts[^1];

        Assert.Equal((ModelChangeState.New, "12 trójkątów"), import.Changes.Where(change => change.Name == "Hat").Select(change => (change.State, change.Details)).Single());
        Assert.Contains(import.Notes, note => note.Text == "Część „Hat” nie była połączona z kośćmi, więc porusza się z „Arm”.");
        Assert.Contains(import.Notes, note => note.Text == "Obraz Red miał 20×20. Boki tekstury w grze to potęgi dwójki, więc ma teraz 16×16.");
        Assert.Equal(("Hat", 12 * 3), (hat.MeshName, hat.Mesh.Indices.Length));
        Assert.All(hat.Mesh.Skin, skin => Assert.Equal((Vector4.UnitX, 1u), (skin.Position, skin.Bones & 255)));
        Assert.Equal((16, 16), (hat.Material.Texture!.Levels[0].Width, hat.Material.Texture.Levels[0].Height));
        Assert.Equal([0, 0, 255, 255], hat.Material.Texture.Levels[0].Pixels[..4]);
        Assert.Equal([Copies + "Red.(Texture).xdb", Copies + "Red.dds", Model, ExchangeFixture.Geometry], import.Files.Keys.Order(StringComparer.Ordinal));
        Assert.True(import.CanSave);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void Missing_part_is_a_question(int answer, int parts)
    {
        _game.Export();
        _game.Edit(scene => scene with { Nodes = [.. scene.Nodes.Where(node => node.Name != "Stone")] });

        var question = Assert.Single(_game.Import().Questions);
        Assert.Equal(("W pliku nie ma części „Stone”. Co z nią zrobić?", null), (question.Text, question.Answer));
        var import = _game.Import((question.Id, answer));

        Assert.Equal((0, answer == 0), (import.Open, import.CanSave));
        Assert.Equal(parts, Read(import.Library, Hero).Parts.Count(part => part.Mesh.Indices.Length > 0));
    }

    [Fact]
    public void New_picture_replaces_only_the_texture()
    {
        _game.Export();
        EditImage("Cloth", PngFile.Write(Paint(32, 16, 10, 200, 10)));

        var import = _game.Import();
        var texture = Read(import.Library, Hero).Parts[0].Material.Texture!.Levels[0];

        Assert.Equal("32×16 zamiast 16×16", import.Changes.Single(change => change.State == ModelChangeState.Changed).Details);
        Assert.Equal(["Units/Cloth.dds", "Units/Cloth.xdb"], import.Files.Keys.Order());
        Assert.Contains("<Width>32</Width><Height>16</Height>", ReadText(import, "Units/Cloth.xdb"), StringComparison.Ordinal);
        Assert.InRange(texture.Pixels[1], 196, 204);
    }

    [Fact]
    public void Picture_the_program_cannot_read_stops_the_save()
    {
        _game.Export();
        EditImage("Cloth", [1, 2, 3]);
        Assert.Equal(["Units/Cloth.dds"], _game.Import().Files.Keys); // Taki plik czyta moduł okien.

        EditImage("Cloth", [4, 5]);
        var import = _game.Import();

        Assert.Equal((false, 1), (import.CanSave, import.Open));
        Assert.Contains(import.Notes, note => note is { IsProblem: true, Text: "Nie odczytano obrazu Cloth. Zapisz go w edytorze jako PNG." });
        Assert.Throws<InvalidDataException>(() => _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere));
    }

    [Fact]
    public void Renamed_bone_is_a_question_and_the_answer_brings_it_back()
    {
        _game.Export();
        EditNode("Arm", node => node with { Name = "Arn" });

        var question = Assert.Single(_game.Import().Questions);
        Assert.Equal("Kości „Arn” gra nie zna, a w pliku brakuje kości „Arm”.", question.Text);
        AssertUnchanged(_game.Import((question.Id, 0)), questions: 1);
        // Druga odpowiedź oddaje wierzchołki kości nadrzędnej.
        var other = _game.Import((question.Id, 1));
        Assert.Equal(["Body"], Changed(other));
        Assert.All(Read(other.Library, Hero).Parts[0].Mesh.Skin, skin => Assert.Equal(0u, skin.Bones & 255));
    }

    [Fact]
    public void Changed_motion_is_written_as_an_animation_of_the_game()
    {
        _game.Export();
        _game.Edit(scene => scene with { Animations = [scene.Animations[0] with { Tracks = [.. scene.Animations[0].Tracks.Select(Faster)] }] });

        var import = _game.Import();
        var clip = GrannyReader.ReadClip(import.Files[Clip]);
        var turn = new LinearAnimator().GetTransform(clip, clip.Tracks.Single(track => track.Bone == "Arm"), 0.2f).Rotation;

        Assert.Equal([Clip], import.Files.Keys);
        Assert.Equal("0.5 s zamiast 1 s", import.Changes.Single(change => change.Name == "move").Details.Replace(',', '.'));
        Assert.Equal((0.5f, 0.1f), (clip.Duration, clip.TimeStep));
        Assert.Equal(1, Math.Abs(Quaternion.Dot(Turn(MathF.Sin(0.4f * MathF.PI) / 2), turn)), 5);

        static GltfTrack Faster(GltfTrack track) => track with { Rotation = Half(track.Rotation), Position = Half(track.Position), Scale = Half(track.Scale) };
        static GltfChannel? Half(GltfChannel? channel) => channel is null ? null : channel with { Times = [.. channel.Times.Select(time => time / 2)] };
    }

    [Fact]
    public void New_animation_joins_the_set_of_the_object()
    {
        _game.Export();
        _game.Edit(scene => scene with { Animations = [.. scene.Animations, scene.Animations[0] with { Name = "happy" }] });

        var import = _game.Import();
        var library = import.Library;
        var added = library.FindAnimations(import.File, library.ReadObject(import.File)).Single(animation => animation.Name == "happy");

        Assert.Equal(ModelChangeState.New, import.Changes.Single(change => change.Name == "happy").State);
        Assert.Contains("Hero.(AnimSet).xdb\0" + Copies + "happy.xdb", string.Join('\0', import.Files.Keys.Order(StringComparer.Ordinal).Reverse().Select(path => path.Replace("Units/Hero.(AnimSet)", "Hero.(AnimSet)", StringComparison.Ordinal))), StringComparison.Ordinal);
        Assert.Equal(1, GrannyReader.ReadClip(import.Files[library.ReadObject(added.Field)!.ContentFile!.Path]).Duration, 4);
        Assert.StartsWith("<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>happy</Kind>", ReadText(import, Set), StringComparison.Ordinal);
    }

    [Fact]
    public void Several_new_animations_join_the_set_together()
    {
        _game.Export();
        _game.Edit(scene => scene with { Animations = [.. scene.Animations, scene.Animations[0] with { Name = "happy" }, scene.Animations[0] with { Name = "stir01" }] });

        var import = _game.Import();
        var library = import.Library;

        Assert.Equal(["move", "happy", "stir01"], library.FindAnimations(import.File, library.ReadObject(import.File)).Select(animation => animation.Name));
        Assert.Equal(1, ReadText(import, Set).Split("<animations>").Length - 1);
    }

    [Fact]
    public void Model_with_its_own_skeleton_replaces_the_one_from_the_game()
    {
        _game.Export();
        _game.Edit(scene => scene with { Nodes = [.. scene.Nodes.Select(node => node with { Name = node.Name switch { "Root" => "Tail", "Arm" => "Finger", var name => name } })] });

        var question = Assert.Single(_game.Import().Questions);
        Assert.Equal("Szkielet w pliku jest inny niż w grze (0 z 2 kości ma znaną nazwę). Którego użyć?", question.Text);
        var import = _game.Import((question.Id, 0));
        var model = Read(import.Library, Hero);

        Assert.True(import.CanSave);
        Assert.Equal([("Tail", -1), ("Finger", 0)], model.Skeleton!.Bones.Select(bone => (bone.Name, bone.Parent)));
        Assert.Equal(new(0, 0, 1), model.Skeleton.Bones[1].Rest.Position);
        AssertClose(Matrix4x4.CreateTranslation(0, 0, -1), model.Skeleton.Bones[1].InverseBind);
        Assert.Contains(GrannyReader.ReadClip(import.Files[Clip]).Tracks, track => track.Bone == "Finger");
        // Z cudzym szkieletem ruszają się wszystkie części.
        Assert.All(model.Parts, part => Assert.NotEmpty(part.Mesh.Skin));
    }

    [Fact]
    public void Model_from_elsewhere_is_compared_with_the_game()
    {
        _game.Export();
        Assert.True(_game.Exchange.IsExportOf(_game.Load().GetFile(Hero)!, _game.File));
        File.Delete(Path.ChangeExtension(_game.File, ExchangeNotes.Extension));

        Assert.False(_game.Exchange.IsExportOf(_game.Load().GetFile(Hero)!, _game.File));
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void Broken_file_is_refused_with_a_reason()
    {
        _game.Export();
        var whole = File.ReadAllBytes(_game.File);
        foreach (var broken in new[] { [], whole[..100], [.. "to nie jest model"u8] })
        {
            File.WriteAllBytes(_game.File, broken);
            Assert.Throws<InvalidDataException>(() => _game.Import());
        }
        _game.AddText("Units/light.xdb", "<AmbientLight/>");
        var library = _game.Load();
        Assert.False(_game.Exchange.CanExchange(library, library.GetFile("Units/light.xdb")!));
        Assert.True(_game.Exchange.CanExchange(library, library.GetFile(Model)!));
    }

    [Fact]
    public void Saved_model_is_in_the_game_and_can_be_taken_back()
    {
        _game.Export();
        AddHat();
        var summary = _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);

        Assert.Equal((Hero, 4), (summary.Path, summary.Files.Count));
        Assert.All(new[] { Hero, Twin }, path => Assert.Equal(3, _game.Open(path).Content.Parts.Count));
        Assert.True(_game.Import().IsInGame);
        var library = _game.Load();
        var file = library.GetFile(Hero)!;
        Assert.Equal([_game.Mod], _game.Exchange.FindSaved(library, file));

        var restored = _game.Exchange.Restore(library, file);
        Assert.Equal(summary.Files, restored.Files);
        Assert.Equal([_game.Mod], restored.Mods);
        Assert.Empty(restored.Others);
        Assert.False(File.Exists(_game.Mod)); // Niczego więcej w nim nie było.
        Assert.Equal(2, _game.Open(Hero).Content.Parts.Count);
    }

    [Fact]
    public void Original_comes_from_the_game_and_not_from_the_mod()
    {
        _game.Export();
        var untouched = File.ReadAllBytes(_game.File);
        AddHat();
        // Model bez zapisków, na przykład przysłany przez kogoś.
        File.Delete(Path.ChangeExtension(_game.File, ExchangeNotes.Extension));
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);

        var again = _game.Import();
        Assert.True(again.IsInGame);
        Assert.Equal((2, 3), (Read(again.Original, Hero).Parts.Count, Read(again.Library, Hero).Parts.Count));

        // Eksport zrobiony już z moda też nie udaje oryginału.
        _game.Export();
        Assert.Equal(2, Read(_game.Import().Original, Hero).Parts.Count);

        // Plik z oryginalnym modelem nie ma czego zmieniać, choć w modzie jest inny.
        File.WriteAllBytes(_game.File, untouched);
        File.Delete(Path.ChangeExtension(_game.File, ExchangeNotes.Extension));
        AssertUnchanged(_game.Import());
    }

    [Fact]
    public void Original_returns_from_every_mod_and_object()
    {
        var other = Path.Combine(Path.GetDirectoryName(_game.Mod)!, "Smok.h5u");
        var game = Directory.EnumerateFiles(Path.Combine(_game.Game.Path, "data"), "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        _game.Export();
        AddHat();
        // Ten sam model zapisany z postaci, z jej bliźniaka i z samego pliku Model, w dwóch modach.
        File.Delete(Path.ChangeExtension(_game.File, ExchangeNotes.Extension));
        _game.Exchange.Save(_game.Import(Model), _game.Mod, ImportTarget.Everywhere);
        _game.Exchange.Save(_game.Import(Twin), _game.Mod, ImportTarget.Everywhere);
        _game.Exchange.Save(_game.Import(Twin), other, ImportTarget.Everywhere);
        ModArchive.Save(_game.Mod, new Dictionary<string, byte[]> { ["Units/own.txt"] = [1] }, _game.Load());
        var (library, changed) = _game.Open(Hero);
        Assert.Equal(3, changed.Parts.Count);
        Assert.Equal([other, _game.Mod], _game.Exchange.FindSaved(library, library.GetFile(Hero)!).Order());

        var restored = _game.Exchange.Restore(library, library.GetFile(Hero)!);

        Assert.Equal((2, 0), (restored.Mods.Count, restored.Others.Count));
        Assert.Equal((2, 2), (_game.Open(Hero).Content.Parts.Count, _game.Open(Twin).Content.Parts.Count));
        Assert.False(File.Exists(other));
        Assert.Equal("\u0001", ReadGame("Units/own.txt"));
        library = _game.Load();
        Assert.Empty(_game.Exchange.FindSaved(library, library.GetFile(Hero)!));
        // Pliki gry są tylko do odczytu: po całej pracy są takie same co do bajtu i nie przybyło nowych.
        Assert.Equal(game.Keys.Order(), Directory.EnumerateFiles(Path.Combine(_game.Game.Path, "data"), "*", SearchOption.AllDirectories).Order());
        Assert.All(game, file => Assert.Equal(file.Value, File.ReadAllBytes(file.Key)));
        Assert.Throws<InvalidDataException>(() => new ModArchive(Path.Combine(_game.Game.Path, "data", "data.pak")));
    }

    [Fact]
    public void Changes_from_foreign_mods_are_named_and_stay()
    {
        _game.Export();
        EditImage("Cloth", PngFile.Write(Paint(16, 16, 10, 200, 10)));
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);
        _game.Game.AddArchive("UserMODs/Cudzy.h5u", ("Units/Rock.(Material).xdb", "<Material/>", DateTime.Now.AddYears(1)));
        var library = _game.Load();

        Assert.Equal(["Cudzy.h5u"], _game.Exchange.Restore(library, library.GetFile(Hero)!).Others);
        Assert.False(File.Exists(_game.Mod));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(_game.Mod)!, "Cudzy.h5u")));
    }

    [Fact]
    public void Model_can_be_saved_for_one_object()
    {
        _game.Export();
        AddHat();
        EditTrack();
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.OnlyHere);

        var (library, hero) = _game.Open(Hero);
        Assert.Equal((3, 2), (hero.Parts.Count, _game.Open(Twin).Content.Parts.Count));
        // Kopie plików binarnych mają własne identyfikatory, a oryginały zostają.
        Assert.Equal((2f, 1f), (Duration(library, Hero), Duration(library, Twin)));
        Assert.All(new[] { ExchangeFixture.Geometry, Clip, Model, Set }, path => Assert.Single(library.GetFile(path)!.Versions));

        // Drugi zapis, tym razem dla wszystkich, sprząta kopie po pierwszym.
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);
        library = _game.Load();
        Assert.Equal((3, 3), (Read(library, Hero).Parts.Count, Read(library, Twin).Parts.Count));
        Assert.Single(library.GetFile(Hero)!.Versions);
        Assert.DoesNotContain(library.Files, item => item.Path.StartsWith(Copies, StringComparison.Ordinal) && item.Extension == ".xdb" && !item.Name.StartsWith("Red", StringComparison.Ordinal));
    }

    [Fact]
    public void New_object_leaves_the_game_alone()
    {
        _game.Export();
        AddHat();
        var import = _game.Import();
        Assert.Throws<InvalidDataException>(() => _game.Exchange.Save(import, _game.Mod, ImportTarget.NewObject, " "));

        var summary = _game.Exchange.Save(import, _game.Mod, ImportTarget.NewObject, "Mój bohater");
        var (library, content) = _game.Open(summary.Path);

        Assert.Equal("Shantiri/Modele/Moj_bohater/Moj_bohater.(Character).xdb", summary.Path);
        Assert.All(summary.Files, path => Assert.True(path.StartsWith("Shantiri/Modele/", StringComparison.Ordinal) || path.StartsWith("bin/", StringComparison.Ordinal), path));
        Assert.Equal((3, 2, 2), (content.Parts.Count, Read(library, Hero).Parts.Count, Read(library, Twin).Parts.Count));
        Assert.Equal(1f, Duration(library, summary.Path));
    }

    [Fact]
    public void Model_alone_cannot_take_animations_that_belong_to_the_character()
    {
        _game.Export(Model);
        EditTrack();
        var error = Assert.Throws<InvalidDataException>(() => _game.Exchange.Save(_game.Import(Model), _game.Mod, ImportTarget.OnlyHere));

        Assert.Contains("Otwórz postać", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(_game.Mod));
    }

    [Fact]
    public void Designer_and_models_share_one_mod()
    {
        const string designed = "<AnimSet><!--projektant--><animations><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>";
        ModArchive.Save(_game.Mod, new Dictionary<string, byte[]> { [Set] = Encoding.UTF8.GetBytes(designed), ["Units/own.txt"] = [1] }, _game.Load());
        _game.Export();
        _game.Edit(scene => scene with
        {
            Animations = [new("happy", [new(2, null, new([0, 1], [GltfChannel.ToVector(Turn(0)), GltfChannel.ToVector(Turn(1))]), null)])],
        });
        _game.Exchange.Save(_game.Import(), _game.Mod, ImportTarget.Everywhere);
        Assert.Contains("happy", ReadGame(Set), StringComparison.Ordinal);

        // Zapis projektanta nie gubi listy plików modelu, a wycofanie modelu przywraca wersję projektanta.
        ModArchive.Save(_game.Mod, new Dictionary<string, byte[]> { ["Units/own.txt"] = [2] }, _game.Load());
        var library = _game.Load();
        Assert.Equal(["Test.h5u"], _game.Exchange.Restore(library, library.GetFile(Hero)!).Others);

        Assert.Equal(designed, ReadGame(Set));
        Assert.Equal("\u0002", ReadGame("Units/own.txt"));
        Assert.DoesNotContain(_game.Load().Files, file => file.Path.StartsWith("Shantiri/", StringComparison.Ordinal));
    }

    [Fact]
    public void Foreign_mod_and_newer_files_are_noticed()
    {
        _game.Export();
        EditImage("Cloth", PngFile.Write(Paint(16, 16, 10, 200, 10)));
        _game.Game.AddLoose("Units/Cloth.dds", DdsWriter.Write(Paint(16, 16, 1, 1, 1), DdsFormat.Dxt1));
        var import = _game.Import();

        Assert.Contains(import.Notes, note => note.Text.StartsWith("Od eksportu zmienił się plik Cloth.dds", StringComparison.Ordinal) && !note.IsProblem);
        _game.Game.AddArchive("UserMODs/Test.h5u", ("a.txt", "cudzy", GameFixture.Old));
        Assert.Contains("nie powstał w SHANTIRI", Assert.Throws<InvalidDataException>(() => _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere)).Message, StringComparison.Ordinal);
    }

    private static string[] Changed(ModelImport import) => [.. import.Changes.Where(change => change.State != ModelChangeState.Same).Select(change => change.Name)];

    private static void AssertUnchanged(ModelImport import, int questions = 0)
    {
        Assert.Empty(Changed(import));
        Assert.Empty(import.Notes);
        Assert.Empty(import.Files);
        Assert.Empty(import.Users);
        Assert.Equal(questions, import.Questions.Count);
    }

    private static void AssertClose(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var i = 0; i < 16; i++)
            Assert.Equal(expected[i / 4, i % 4], actual[i / 4, i % 4], 4);
    }

    private static float Duration(IResourceLibrary library, string path)
    {
        var file = library.GetFile(path)!;
        var clip = library.ReadObject(library.FindAnimations(file, library.ReadObject(file)).Single(animation => animation.Name == "move").Field)!.ContentFile!;
        return ((ResourceLibrary)library).Read(clip, GrannyReader.ReadClip).Duration;
    }

    private static string ReadText(ModelImport import, string path) => Encoding.UTF8.GetString(import.Files[path]);

    private string ReadGame(string path)
    {
        var library = (ResourceLibrary)_game.Load();
        return library.Read(library.GetFile(path)!, Encoding.UTF8.GetString);
    }

    private void EditNode(string name, Func<GltfNode, GltfNode> edit) =>
        _game.Edit(scene => scene with { Nodes = [.. scene.Nodes.Select(node => node.Name == name ? edit(node) : node)] });

    private void EditPart(string name, Func<GltfPrimitive, GltfPrimitive> edit) =>
        _game.Edit(scene => scene with { Meshes = [.. scene.Meshes.Select(mesh => mesh.Name == name ? mesh with { Primitives = [.. mesh.Primitives.Select(edit)] } : mesh)] });

    private void EditImage(string name, byte[] file) =>
        _game.Edit(scene => scene with { Images = [.. scene.Images.Select(image => image.Name == name ? image with { File = file } : image)] });

    /// <summary>Ruch trwa dwa razy dłużej.</summary>
    private void EditTrack() => _game.Edit(scene => scene with
    {
        Animations = [.. scene.Animations.Select(animation => animation with
        {
            Tracks = [.. animation.Tracks.Select(track => track with { Rotation = track.Rotation is { } turns ? turns with { Times = [.. turns.Times.Select(time => time * 2)] } : null })],
        })],
    });

    /// <summary>Nowy obiekt nad głową, z własnym materiałem i bez kości.</summary>
    private void AddHat() => _game.Edit(scene =>
    {
        var box = CreateBox("Hat", 0, new(0, 0, 2.5f), Vector3.One, _ => []);
        var part = new GltfPrimitive([.. box.Vertices.Select(vertex => Vector3.Transform(vertex.Position, ExchangeAxes.ToGltf))],
            [.. box.Vertices.Select(vertex => Vector3.TransformNormal(vertex.Normal, ExchangeAxes.ToGltf))], [.. box.Vertices.Select(vertex => vertex.Texture)], [], [], box.Indices, scene.Materials.Count);
        return scene with
        {
            Nodes = [.. scene.Nodes, new("Hat", -1, GltfTransform.Identity, scene.Meshes.Count)],
            Meshes = [.. scene.Meshes, new("Hat", [part])],
            Materials = [.. scene.Materials, new("Red", Vector4.One, scene.Images.Count)],
            Images = [.. scene.Images, new("Red", PngFile.Write(Paint(20, 20, 255, 0, 0)))],
        };
    });
}
