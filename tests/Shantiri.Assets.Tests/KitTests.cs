using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Kits;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Cięcie modelu na części i składanie. Jednostka to słup z czterech pięter: nogi, tułów i głowa, a obok miecz jako osobna siatka.</summary>
public sealed class KitTests : IDisposable
{
    private const string Unit = "Units/Guard.(Character).xdb", Model = "Units/Guard.(Model).xdb";
    private const string Geometry = "bin/Geometries/" + Id + "7", Skeleton = "bin/Skeletons/" + Id + "8";
    private const string Bench = "Units/Bench.(Model).xdb";
    private const string Captain = "Units/Captain.(Model).xdb";
    private const string Id = "00000000-0000-0000-0000-00000000000";
    private const float HeadStart = 3;

    private readonly ExchangeFixture _game = new();
    private readonly ModelDesigner _designer = new(new LinearAnimator());
    private readonly ModelKitStore _store;
    private readonly IResourceLibrary _library;
    private ModelKit _kit;
    private IModelWorkshop _workshop;

    public KitTests()
    {
        _game.AddText(Unit, "<Character><Model href=\"Guard.(Model).xdb#xpointer(/Model)\"/></Character>");
        _game.AddText(Model, $"""
            <Model ObjectRecordID="5"><Materials>
              <Item href="#n:inline(Material)" id="cloth"><Material><Texture href="Cloth.xdb#xpointer(/Texture)"/></Material></Item>
              <Item href="Rock.(Material).xdb#xpointer(/Material)"/>
            </Materials>
            <Geometry href="#n:inline(Geometry)" id="mesh"><Geometry><uid>{Id}7</uid><NumMeshes>2</NumMeshes>
              <MaterialQuantities><Item>1</Item><Item>1</Item></MaterialQuantities><MeshNames><Item>BodyShape</Item><Item>SwordShape</Item></MeshNames></Geometry></Geometry>
            <Skeleton href="#n:inline(Skeleton)" id="bones"><Skeleton><uid>{Id}8</uid></Skeleton></Skeleton></Model>
            """);
        var body = PartBuilder.Build(CreateColumn(0, [(0, 1), (1, 1), (2, 1), (HeadStart, 1), (4, 1), (5, 0.5f)], z => [new(z < 1.5f ? 1 : z < 3.5f ? 2 : 3, 1)]), [], [.. Enumerable.Repeat(-1, 5 * 24 + 6)], true, out _);
        var sword = PartBuilder.Build(CreateBox("SwordShape", 1, new(3, 0, 2), Vector3.One, _ => [new(4, 1)]), [], [.. Enumerable.Repeat(-1, 36)], true, out _);
        _game.Game.AddLoose(Geometry, GeometryWriter.Write(Envelope(Block(2, [])), new Dictionary<(int, int), GamePart>(), [body, sword]));
        _game.Game.AddLoose(Skeleton, GrannyWriter.WriteSkeleton(null, new("Guard",
        [
            new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity),
            new("L_Leg", 0, Place(0, 0, 0), Matrix4x4.Identity),
            new("Spine", 0, Place(0, 0, 2), Matrix4x4.CreateTranslation(0, 0, -2)),
            new("Head", 2, Place(0, 0, 2), Matrix4x4.CreateTranslation(0, 0, -4)),
            new("Sword", 0, Place(3, 0, 2), Matrix4x4.CreateTranslation(-3, 0, -2)),
        ])));
        AddCaptain();
        _game.AddText(Bench, $"""
            <Model><Materials><Item href="Rock.(Material).xdb#xpointer(/Material)"/></Materials>
            <Geometry href="#n:inline(Geometry)" id="bench"><Geometry><uid>{Id}4</uid><NumMeshes>1</NumMeshes>
              <MaterialQuantities><Item>1</Item></MaterialQuantities><MeshNames><Item>BenchShape</Item></MeshNames></Geometry></Geometry></Model>
            """);
        var bench = PartBuilder.Build(CreateBox("BenchShape", 0, new(0, 0, 1), new(4, 1, 1), _ => []), [], [.. Enumerable.Repeat(-1, 36)], false, out _);
        _game.Game.AddLoose($"bin/Geometries/{Id}4", GeometryWriter.Write(Envelope(Block(2, [])), new Dictionary<(int, int), GamePart>(), [bench]));
        _library = _game.Load();
        _store = new(Path.Combine(_game.Game.Path, "Kits"));
        _kit = _store.Add(_designer.CreateKit(_library, _designer.FindModel(_library, _library.GetFile(Unit)!)!, "Strażnik"));
        _workshop = _designer.Open(_library, _kit, _store.GetFolder(_kit));
    }

    public void Dispose() => _game.Dispose();

    private string File => Path.Combine(_game.Game.Path, "Czesc.glb");

    [Fact]
    public void Bones_decide_the_first_cut_and_a_separate_mesh_is_a_whole_place()
    {
        Assert.Equal([("Głowa", false), ("Tułów", false), ("Nogi", false), ("Broń", true)], _kit.Slots.Select(slot => (slot.Name, slot.IsWhole)));
        Assert.Equal([18, 16, 8, 12], Enumerable.Range(0, 4).Select(slot => _kit.Cut.Count(value => value == slot)));
        Assert.Equal(Model, _kit.Model);
    }

    [Fact]
    public void All_original_parts_together_are_the_original()
    {
        var import = _workshop.Compose(_kit, new());

        Assert.Empty(import.Files);
        Assert.All(import.Changes, change => Assert.Equal(ModelChangeState.Same, change.State));
        Assert.Equal(GetTriangles(Read(_library, Model)), GetTriangles(_workshop.Show(_kit, new()).Model));
    }

    [Fact]
    public void Empty_place_removes_only_its_triangles_and_keeps_the_rest_byte_for_byte()
    {
        var import = _workshop.Compose(_kit, new KitLook().Choose(FindSlot("Głowa"), KitLook.None));

        Assert.True(import.CanSave);
        var (before, after) = (Read(_library, Model), Read(import.Library, Model));
        Assert.Equal(before.Parts[0].Mesh.Indices.Length / 3 - _kit.Cut.Count(slot => slot == 0), after.Parts[0].Mesh.Indices.Length / 3);
        Assert.Subset(before.Parts[0].Mesh.Vertices.ToHashSet(), after.Parts[0].Mesh.Vertices.ToHashSet());
        Assert.Equal(before.Parts[1].Mesh.Vertices, after.Parts[1].Mesh.Vertices);
    }

    [Fact]
    public void Portrait_shows_the_whole_head_where_the_pose_puts_it()
    {
        var view = _workshop.Show(_kit, new());
        var still = _workshop.FindPortrait(view, null)!;
        Matrix4x4[] bones = [.. Enumerable.Repeat(Matrix4x4.Identity, 5)];
        bones[3] = Matrix4x4.CreateTranslation(0, 0, 2);
        var moved = _workshop.FindPortrait(view, new(bones, [1, 1]))!;

        // Kość głowy rusza dwoma najwyższymi pierścieniami.
        Assert.InRange(still.Center.Z, HeadStart, 5);
        Assert.True(still.Size > 1);
        Assert.Equal(still.Center + new Vector3(0, 0, 2), moved.Center);
        Assert.Null(_workshop.FindPortrait(_workshop.ShowPart(_kit, FindSlot("Broń"), null), null));
    }

    [Fact]
    public void Removed_mesh_leaves_no_triangles()
    {
        var import = _workshop.Compose(_kit, new KitLook().Choose(FindSlot("Broń"), KitLook.None));

        Assert.True(import.CanSave);
        Assert.Equal("BodyShape", Assert.Single(Read(import.Library, Model).Parts).MeshName);
    }

    [Fact]
    public void Part_exported_for_the_editor_comes_back_as_its_own_place()
    {
        foreach (var slot in _kit.Slots)
        {
            _workshop.Export(_kit, slot.Id, File);
            var check = _workshop.Check(_kit, File, slot.Id, isPulled: false);

            Assert.Equal(slot.Id, _workshop.GuessSlot(_kit, File));
            Assert.Equal((0, true, slot.IsWhole), (check.OpenPoints, check.CanAdd, check.EdgePoints == 0));
            Assert.Equal(_kit.Cut.Count(value => _kit.Slots[value] == slot), check.Triangles);
            Assert.Empty(check.Notes);
        }
    }

    [Fact]
    public void Part_moved_only_by_the_weapon_bone_replaces_the_weapon()
    {
        _workshop.Export(_kit, FindSlot("Broń"), File);
        var scene = GltfReader.Read(System.IO.File.ReadAllBytes(File));
        System.IO.File.WriteAllBytes(File, GltfWriter.Write(scene with { Nodes = [.. scene.Nodes.Select(node => node.Name == "Bron" ? node with { Name = "Kosa" } : node)] }));

        Assert.Equal(FindSlot("Broń"), _workshop.GuessSlot(_kit, File));
    }

    [Fact]
    public void New_head_closes_on_the_cut_and_goes_to_the_game()
    {
        Save(CreateColumn(0, [(HeadStart, 1), (4, 2), (6, 1)], z => z > 3.5f ? [new(3, 1)] : [new(2, 1)]));
        AddPart("Głowa", isPulled: false, out var check);

        Assert.Equal((4, 0), (check.EdgePoints, check.OpenPoints));
        var import = _workshop.Compose(_kit, _kit.Look);
        var after = Read(import.Library, Model);

        Assert.True(import.CanSave);
        Assert.Equal(["BodyShape", "SwordShape", "Czesc"], after.Parts.Select(part => part.MeshName));
        Assert.Equal(6, after.Max.Z);
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(after));
        // Materiał z pliku z gry nie dostał kopii: część wskazuje ten sam obraz.
        Assert.DoesNotContain(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
        Assert.Equal(after.Parts[0].Material.Texture!.Levels[0].Pixels, after.Parts[2].Material.Texture!.Levels[0].Pixels);
        // Na linii cięcia obie części mają te same punkty i wagi, więc nie rozejdą się w ruchu.
        var (head, rest) = (GetEdge(after.Parts[2].Mesh), GetEdge(after.Parts[0].Mesh));
        Assert.Equal(4, head.Count);
        Assert.Equal(rest, head);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    public void Pulled_edge_has_no_gap_even_with_another_number_of_points(int sides)
    {
        Save(CreateColumn(0, [(HeadStart + 0.1f, 1.02f), (4, 1), (5, 0.5f)], _ => [new(3, 1)], sides));

        Assert.InRange(_workshop.Check(_kit, File, FindSlot("Głowa"), isPulled: false).OpenPoints, 1, 4);
        AddPart("Głowa", isPulled: true, out var check);

        Assert.Equal(0, check.OpenPoints);
        var after = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        Assert.Equal(GetEdge(after.Parts[0].Mesh), GetEdge(after.Parts[2].Mesh));
        Assert.All(FindRim(after.Parts[2].Mesh), place => Assert.Equal(HeadStart, place.Z));
    }

    [Fact]
    public void Addition_lies_on_top_and_takes_its_own_texture()
    {
        // Strażnik ma dwa materiały z gry, więc słoma jest trzecim materiałem.
        Save(CreateBox("Hat", 2, new(0, 0, 5.5f), new(3, 3, 0.2f), _ => []), scene => scene with
        {
            Materials = [.. scene.Materials, new("Straw", Vector4.One, scene.Images.Count)], Images = [.. scene.Images, new("Straw", PngFile.Write(Paint(32, 32, 120, 90, 30)))],
        });
        Assert.Null(_workshop.GuessSlot(_kit, File));
        AddPart(null, isPulled: false, out var check);

        Assert.Equal((12, 0, "Head"), (check.Triangles, check.EdgePoints, Assert.Single(check.Bones)));
        Assert.Contains("porusza się w całości z „Head”", Assert.Single(check.Notes).Text, StringComparison.Ordinal);
        var (before, after) = (Read(_library, Model), Read(_workshop.Compose(_kit, _kit.Look).Library, Model));
        Assert.Equal(before.Parts.Count + 1, after.Parts.Count);
        Assert.Equal(before.Parts[0].Mesh.Vertices, after.Parts[0].Mesh.Vertices);
        Assert.Equal(32, after.Parts[2].Material.Texture!.Levels[0].Width);
    }

    [Fact]
    public void Placed_part_goes_to_the_game_where_it_was_put()
    {
        AddHat();
        var before = GetPart(_kit);
        _kit = _kit.WithPlace("p1", new(X: 1, Z: 2, TurnZ: 90, SizeX: 2));

        var after = GetPart(_kit);
        // Szeroki na 3 kapelusz ma teraz 6 na 3, a po obrocie 3 na 6. Środek przesunął się o (1, 0, 2).
        Assert.Equal((new(-0.5f, -3, 7.4f), new(2.5f, 3, 7.6f)), Round(GetBox(after.Vertices.Select(vertex => vertex.Position))));
        Assert.Equal(before.Skin.Select(skin => skin.Bones), after.Skin.Select(skin => skin.Bones));
        Assert.All(after.Vertices, vertex => Assert.Equal(1, vertex.Normal.Length(), 1e-2f));
        Assert.Equal(new Vector3(1, 0, 7.5f), Assert.Single(_workshop.Show(_kit, _kit.Look).Pieces, piece => piece.Part == "p1").Center);
        // W modzie jest to, co na podglądzie, a plik części w zestawie zostaje taki, jaki był.
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)));
        Assert.Equal(GetTriangles(_workshop.ShowPart(_kit.WithPlace("p1", new()), null, "p1").Model), GetTriangles(new("", [new(before, new())], default, default, [])));
    }

    [Fact]
    public void Edge_of_a_placed_head_stays_on_the_cut()
    {
        Save(CreateColumn(0, [(HeadStart, 1), (4, 2), (6, 1)], z => z > 3.5f ? [new(3, 1)] : [new(2, 1)]));
        AddPart("Głowa", isPulled: false, out _);
        _kit = _kit.WithPlace("p1", new(X: 0.5f, Z: 1, Size: 1.5f, Pull: 0.5f));

        var after = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        Assert.Equal(GetEdge(after.Parts[0].Mesh), GetEdge(after.Parts[2].Mesh));
        Assert.True(after.Max.Z > 6.5f);
    }

    [Fact]
    public void New_shape_goes_to_the_game_and_the_start_of_the_part_stays()
    {
        AddHat();
        var plain = GetBox(GetPart(_kit).Vertices.Select(vertex => vertex.Position));
        var axis = _workshop.FindShape(_kit, "p1", KitAxis.Side);
        Assert.Equal((KitAxis.Side, true, 3f), (axis.Axis, axis.IsOriginal, MathF.Round(axis.Along.Length(), 2)));

        // Połowa kapelusza od strony, od której zaczyna się oś, zostaje na miejscu.
        var longer = GetPart(SetShape(axis with { Length = 2, From = 0.5f }));
        var (least, most) = GetBox(longer.Vertices.Select(vertex => vertex.Position));
        Assert.Equal(axis.Along.X > 0 ? plain.Min.X : plain.Max.X, axis.Along.X > 0 ? least.X : most.X, 1e-3f);
        Assert.Equal(4.5f, most.X - least.X, 0.05f);
        Assert.Equal(plain.Max.Y - plain.Min.Y, most.Y - least.Y, 0.01f);
        var tip = GetBox(GetPart(SetShape(axis with { Taper = -1 })).Vertices.Where(vertex => Math.Abs(vertex.Position.X - axis.Start.X - axis.Along.X) < 0.01f).Select(vertex => vertex.Position));
        Assert.InRange(tip.Max.Y - tip.Min.Y, 0, 0.1f);

        var bent = SetShape(axis with { Bend = 90, Width = 1.5f });
        var view = _workshop.Show(bent, bent.Look);
        Assert.Equal(GetTriangles(view.Model), GetTriangles(Read(_workshop.Compose(bent, bent.Look).Library, Model)));
        Assert.All(GetPart(bent).Vertices, vertex => Assert.Equal(1, vertex.Normal.Length(), 1e-2f));
        // Zgięcie dzieli duże trójkąty, ale każdy nadal wie, z którego powstał, i nigdzie nie ma szpary.
        var piece = Assert.Single(view.Pieces, piece => piece.Part == "p1");
        Assert.True(piece.Numbers.Length > 12);
        Assert.Equal(Enumerable.Range(0, 12), piece.Numbers.Distinct().Order());
        Assert.Empty(FindRim(GetPart(bent)));

        ModelKit SetShape(KitShape shape) => _kit.WithPart(_kit.Parts[0] with { Shape = shape });
    }

    [Fact]
    public void Edge_of_a_longer_head_stays_on_the_cut()
    {
        Save(CreateColumn(0, [(HeadStart, 1), (4, 2), (6, 1)], z => z > 3.5f ? [new(3, 1)] : [new(2, 1)]));
        AddPart("Głowa", isPulled: false, out _);
        _kit = _kit.WithPart(_kit.Parts[0] with { Shape = _workshop.FindShape(_kit, "p1", null) with { Length = 1.5f, Width = 1.3f, Bend = 20 } });

        var after = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        Assert.Equal(GetEdge(after.Parts[0].Mesh), GetEdge(after.Parts[2].Mesh));
        Assert.True(after.Max.Z > 6.5f);
    }

    [Fact]
    public void Painting_goes_to_the_mod_and_can_be_rubbed_out()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit with { Look = _kit.Look.Choose(head.Slot!, head.Id) };
        var before = Read(_library, Model).Parts[0].Material.Texture!.Levels[0].Pixels;
        var view = _workshop.Show(_kit, _kit.Look);
        var hit = new ModelHit(view.Pieces.Index().First(piece => piece.Item.Part == head.Id).Index, 2, new(0.4f, 0.3f, 0.3f));

        var brush = new KitBrush("#c01010", 1, 0, 1);
        var live = _workshop.Brush(_kit, head.Id, view, hit, brush, isNew: true);
        AssertRed(live.Model, hit);
        Assert.Equal(view.Pieces, live.Pieces);
        AssertRed(_workshop.Brush(_kit, head.Id, view, hit with { Triangle = 3 }, brush, isNew: false).Model, hit);
        var (material, content) = Assert.Single(_workshop.EndBrush());
        Assert.Empty(_workshop.EndBrush());

        _kit = _kit.WithPart(head = head with { Paint = [_store.AddTexture(_kit, material, content)] });
        var saved = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        AssertRed(_workshop.Show(_kit, _kit.Look).Model, hit);
        Assert.Equal(_workshop.Show(_kit, _kit.Look).Model.Parts[hit.Part].Material.Texture!.Levels[0].Pixels, saved.Parts.Last().Material.Texture!.Levels[0].Pixels);
        // Ciało ma tę samą teksturę z gry i zostaje przy niej.
        Assert.Equal(before, saved.Parts[0].Material.Texture!.Levels[0].Pixels);

        view = _workshop.Show(_kit, _kit.Look);
        for (var triangle = 0; triangle < view.Pieces[hit.Part].Numbers.Length; triangle++)
            foreach (var share in new Vector3[] { new(0.8f, 0.1f, 0.1f), new(0.1f, 0.8f, 0.1f), new(0.1f, 0.1f, 0.8f), new(1 / 3f) })
                _workshop.Brush(_kit, head.Id, view, new(hit.Part, triangle, share), brush with { IsErasing = true }, isNew: triangle == 0 && share.X == 0.8f);
        Assert.Empty(Assert.Single(_workshop.EndBrush()).Content);
    }

    [Fact]
    public void Picture_lies_where_it_was_put_and_follows_the_part()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit with { Look = _kit.Look.Choose(head.Slot!, head.Id) };
        var view = _workshop.Show(_kit, _kit.Look);
        var hit = new ModelHit(view.Pieces.Index().First(piece => piece.Item.Part == head.Id).Index, 2, new(0.4f, 0.3f, 0.3f));
        var picture = _store.AddTexture(_kit, "Herb", _workshop.ReadPicture(PngFile.Write(Paint(30, 20, 200, 10, 10))));
        Assert.Equal((30, 20), PngFile.Read(System.IO.File.ReadAllBytes(Path.Combine(_store.GetFolder(_kit), picture.File))) is var read ? (read.Width, read.Height) : default);
        Assert.Contains("PNG", Assert.Throws<InvalidDataException>(() => _workshop.ReadPicture([1, 2, 3])).Message, StringComparison.Ordinal);

        var decal = _workshop.Stick(_kit, head.Id, new("herb", "Herb", picture.File, 0, 0, 0, 0), view, hit);
        Assert.True(decal.Size > 0);
        _kit = _kit.WithPart(head = head with { Decals = [decal], Place = new(X: 1), Shape = _workshop.FindShape(_kit, head.Id, null) with { Width = 1.4f } });
        var model = _workshop.Show(_kit, _kit.Look).Model;
        AssertRed(model, hit);
        Assert.Equal(model.Parts[hit.Part].Material.Texture!.Levels[0].Pixels, Read(_workshop.Compose(_kit, _kit.Look).Library, Model).Parts.Last().Material.Texture!.Levels[0].Pixels);

        // Drugie kliknięcie tylko przenosi obrazek, a przezroczysty nie zostawia śladu.
        var moved = _workshop.Stick(_kit, head.Id, decal, _workshop.Show(_kit, _kit.Look), hit with { Triangle = 4 });
        Assert.Equal(decal.Size, moved.Size);
        Assert.NotEqual(decal.Triangle, moved.Triangle);
        _kit = _kit.WithPart(head with { Decals = [decal with { Opacity = 0 }] });
        Assert.Equal(Find(view.Model, hit), Find(_workshop.Show(_kit, _kit.Look).Model, hit));
    }

    private static void AssertRed(ModelContent model, ModelHit hit)
    {
        var color = Find(model, hit);
        Assert.True(color.X > 2 * color.Y && color.X > 2 * color.Z, $"Kolor to {color}.");
    }

    /// <summary>Kolor tekstury w tym miejscu modelu.</summary>
    private static Vector3 Find(ModelContent model, ModelHit hit)
    {
        var (mesh, image) = (model.Parts[hit.Part].Mesh, model.Parts[hit.Part].Material.Texture!.Levels[0]);
        var place = Enumerable.Range(0, 3).Aggregate(Vector2.Zero, (sum, corner) => sum + mesh.Vertices[mesh.Indices[hit.Triangle * 3 + corner]].Texture * hit.Share[corner]);
        var (x, y) = ((int)((place.X - MathF.Floor(place.X)) * image.Width), (int)((place.Y - MathF.Floor(place.Y)) * image.Height));
        var i = (y * image.Width + x) * 4;
        return new(image.Pixels[i + 2], image.Pixels[i + 1], image.Pixels[i]);
    }

    [Fact]
    public void Part_moves_to_the_body_until_it_touches_it()
    {
        // Płytka wisi obok tułowia, a miecz jest z drugiej strony i nie należy do ciała.
        Save(CreateBox("Plate", 0, new(-3, 0, 2.5f), new(0.2f, 0.4f, 0.4f), _ => [new(2, 1)]));
        AddPart(null, isPulled: false, out _);
        _kit = _kit.WithPlace("p1", _workshop.Snug(_kit, "p1"));

        var place = _kit.FindPart("p1")!.Place;
        Assert.InRange(place.X, 1.5f, 2.2f);
        Assert.Equal((1, 0, 0, 0), (place.Size, place.Pull, place.TurnX, place.TurnZ));
        // Dosunięta część dalej już nie idzie.
        Assert.InRange(Vector3.Distance(place.Move, _workshop.Snug(_kit, "p1").Move), 0, 0.1f);
    }

    [Fact]
    public void Pressed_shell_lies_on_the_body_and_what_stands_out_stays()
    {
        // Pancerz wokół tułowia, trochę od niego większy, z kolcem, który ma sterczeć.
        const float loose = 1.15f;
        var shell = CreateColumn(0, [(1.6f, loose), (2, loose), (2.4f, loose), (2.8f, loose)], _ => [new(2, 1)]);
        var spike = new ImportedVertex(new(-3, 0, 2.2f), -Vector3.UnitX, Vector2.Zero, Vector2.Zero, [new(2, 1)]);
        Save(shell with { Vertices = [.. shell.Vertices, spike], Indices = [.. shell.Indices, 6, shell.Vertices.Length, 10] });
        AddPart(null, isPulled: false, out _);

        var half = GetPart(_kit.WithPlace("p1", new(Pull: 0.5f))).Vertices;
        var full = GetPart(_kit.WithPlace("p1", new(Pull: 1))).Vertices;

        Assert.All(full.Where(vertex => vertex.Position.X > -2), vertex => Assert.InRange(new Vector2(vertex.Position.X, vertex.Position.Y).Length(), 1, 1.08f));
        Assert.All(half.Where(vertex => vertex.Position.X > -2), vertex => Assert.InRange(new Vector2(vertex.Position.X, vertex.Position.Y).Length(), 1.05f, loose));
        Assert.Contains(full, vertex => Vector3.Distance(vertex.Position, spike.Position) < 1e-3f);
    }

    [Fact]
    public void Addition_moves_with_the_chosen_bone()
    {
        AddHat();
        _kit = _kit.WithPart(_kit.Parts[0] with { Motion = new(KitMotionKind.Bone, "L_Leg") });

        Assert.All(GetPart(_kit).Skin, skin => Assert.Equal([new GltfInfluence(1, 1)], ModelExporter.ReadInfluences(skin)));
        Assert.Equal("L_Leg", _workshop.FindBone(_kit, "p1"));
        // Położenia to nie zmienia, a w grze jest to samo co na podglądzie.
        Assert.Equal(GetPart(_kit.WithPart(_kit.Parts[0] with { Motion = KitMotion.FromFile })).Vertices, GetPart(_kit).Vertices);
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)));

        var error = Assert.Throws<InvalidDataException>(() => _workshop.Show(_kit.WithPart(_kit.Parts[0] with { Motion = new(KitMotionKind.Bone, "Ogon") }), _kit.Look));
        Assert.Contains("nie ma kości „Ogon”", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Weapon_goes_to_another_bone_by_its_grip()
    {
        var slot = _kit.Slots[3].Id;
        var sword = _kit.WithPainted(slot, out var painted).FindPart(painted.Id)! with { Id = "p1" };
        _kit = _kit with { Parts = [sword], Look = _kit.Look.Choose(slot, sword.Id) };
        var before = GetPart(_kit).Vertices.Select(vertex => vertex.Position).ToArray();
        _kit = _kit.WithPart(sword with { Motion = new(KitMotionKind.Bone, "L_Leg") });

        // Samo podpięcie zmienia tylko kość.
        Assert.All(GetPart(_kit).Skin, skin => Assert.Equal([new GltfInfluence(1, 1)], ModelExporter.ReadInfluences(skin)));
        Assert.Equal(before, GetPart(_kit).Vertices.Select(vertex => vertex.Position));
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)));

        // Po przeniesieniu miejsce, za które trzymała ją kość miecza, jest przy nowej kości, także gdy miecz jest większy.
        _kit = _kit.WithPlace(sword.Id, new KitPlace(X: 9, Size: 2));
        var place = _workshop.MoveToBone(_kit, sword.Id);
        var grip = Vector3.Transform(new Vector3(3, 0, 2), place.CreateMatrix((before.Aggregate(Vector3.Min) + before.Aggregate(Vector3.Max)) / 2));
        Assert.Equal(2, place.Size);
        // Kość nogi rusza dołem słupa, więc jej miejsce jest na jego osi, poniżej tułowia.
        Assert.InRange(new Vector2(grip.X, grip.Y).Length(), 0, 0.2f);
        Assert.InRange(grip.Z, 0, 1.5f);
    }

    [Fact]
    public void Bigger_head_carries_the_weapon_and_enlarges_the_hat()
    {
        AddHat();
        var slot = _kit.Slots[3].Id;
        var sword = _kit.WithPainted(slot, out var painted).FindPart(painted.Id)! with { Id = "s", Motion = new(KitMotionKind.Bone, "Head") };
        _kit = _kit with { Parts = [_kit.Parts[0] with { Motion = new(KitMotionKind.Bone, "Head") }, sword], Look = _kit.Look.Choose(slot, "s") };

        var (usual, large) = (_workshop.Show(_kit, _kit.Look), _workshop.Show(_kit, _kit.Look with { Proportions = new(Head: 2) }));

        Assert.Equal(GetSize(usual, "s"), GetSize(large, "s"), (a, b) => Vector3.Distance(a, b) < 1e-3f);
        Assert.NotEqual(Find(usual, "s").Piece.Center, Find(large, "s").Piece.Center);
        Assert.Equal(2 * GetSize(usual, "p1"), GetSize(large, "p1"), (a, b) => Vector3.Distance(a, b) < 1e-3f);
        // Uchwyt na podglądzie musi o tym wiedzieć, żeby część nie uciekała spod myszy.
        Assert.Equal((Matrix4x4.Identity, 2f), (Find(large, "s").Piece.Stretch, MathF.Round(Find(large, "p1").Piece.Stretch.M11, 3)));

        static (MeshPart Mesh, KitPiece Piece) Find(KitView view, string part) => view.Pieces.Index().Where(piece => piece.Item.Part == part).Select(piece => (view.Model.Parts[piece.Index].Mesh, piece.Item)).First();

        static Vector3 GetSize(KitView view, string part)
        {
            var box = GetBox(Find(view, part).Mesh.Vertices.Select(vertex => vertex.Position));
            return box.Max - box.Min;
        }
    }

    [Fact]
    public void Addition_goes_to_its_new_bone()
    {
        // Płytka z przodu tułowia trafia na przód głowy, a obręcz wokół tułowia obejmuje głowę.
        Save(CreateBox("Plate", 0, new(0, -1.5f, 2.5f), new(0.4f, 0.2f, 0.4f), _ => [new(2, 1)]));
        AddPart(null, isPulled: false, out _);
        var plate = GetCenter();
        Assert.InRange(plate.Y, -1.3f, -0.5f);
        Assert.InRange(plate.Z, 3.8f, 5);

        Save(CreateColumn(0, [(2, 1.3f), (2.5f, 1.3f)], _ => [new(2, 1)], 8));
        AddPart(null, isPulled: false, out _);
        Assert.InRange(new Vector2(GetCenter().X, GetCenter().Y).Length(), 0, 0.2f);

        // Część ze środkiem w ciele, która jest za mała, żeby otoczyć głowę, nie może się w niej schować.
        Save(CreateBox("Pad", 0, new(0, -0.9f, 2.5f), new(0.4f, 0.6f, 0.4f), _ => [new(2, 1)]));
        AddPart(null, isPulled: false, out _);
        Assert.InRange(new Vector2(GetCenter().X, GetCenter().Y).Length(), 0.6f, 1.6f);
        // Tak samo wtedy, gdy ktoś już ją tam schował ręcznie.
        _kit = _kit.WithPlace("p1", new KitPlace().WithMove(new(0, 0.9f, 1.8f)));
        Assert.InRange(new Vector2(GetCenter().X, GetCenter().Y).Length(), 0.6f, 1.6f);

        Vector3 GetCenter()
        {
            _kit = _kit.WithPart(_kit.Parts[0] with { Motion = new(KitMotionKind.Bone, "Head") });
            var box = GetBox(GetPart(_kit.WithPlace("p1", _workshop.MoveToBone(_kit, "p1"))).Vertices.Select(vertex => vertex.Position));
            return (box.Min + box.Max) / 2;
        }
    }

    [Fact]
    public void Skeleton_shows_places_free_bones_and_what_moves_with_them()
    {
        AddHat();
        Assert.Equal(_workshop.Bones, _workshop.Skeleton.Select(bone => bone.Name));
        Assert.Equal([true, false, false, false, false], _workshop.Skeleton.Select(bone => bone.IsFree));
        Assert.Equal((2, new Vector3(0, 0, 4)), (_workshop.Skeleton[3].Parent, _workshop.Skeleton[3].Place));

        var view = _workshop.Show(_kit, _kit.Look);
        Assert.Equal([null, FindSlot("Głowa")], _workshop.FindPieces(view, "Head").Select(piece => piece.Slot).Order());
        Assert.Equal(FindSlot("Broń"), Assert.Single(_workshop.FindPieces(view, "Sword")).Slot);
        Assert.Empty(_workshop.FindPieces(view, "Root"));
        Assert.Equal("Head", Assert.Single(_workshop.FindBones(view, piece => piece.Part == "p1")));
    }

    [Fact]
    public void Addition_bends_like_the_body_beneath_it()
    {
        // Pancerz od tułowia do głowy trzyma się w pliku jednej kości. Na wysokości 3 jest tułów, a na 4 głowa.
        Save(CreateColumn(0, [(3, 1.1f), (3.5f, 1.1f), (4, 1.1f)], _ => [new(2, 1)]));
        AddPart(null, isPulled: false, out _);
        _kit = _kit.WithPart(_kit.Parts[0] with { Motion = KitMotion.FromBody });

        var part = GetPart(_kit);
        var weights = part.Vertices.Zip(part.Skin, (vertex, skin) => (Z: Math.Round(vertex.Position.Z, 1), Head: ModelExporter.ReadInfluences(skin).Where(bone => bone.Joint == 3).Sum(bone => bone.Weight))).ToArray();
        Assert.All(weights.Where(vertex => vertex.Z == 3), vertex => Assert.Equal(0, vertex.Head, 0.02f));
        Assert.All(weights.Where(vertex => vertex.Z == 3.5), vertex => Assert.Equal(0.5f, vertex.Head, 0.02f));
        Assert.All(weights.Where(vertex => vertex.Z == 4), vertex => Assert.Equal(1, vertex.Head, 0.02f));
    }

    [Fact]
    public void Mirrored_copy_lies_on_the_other_side_and_shares_the_file()
    {
        Save(CreateBox("Plate", 2, new(2, 0.5f, 2.5f), new(0.2f, 0.4f, 0.6f), _ => [new(2, 1)]), scene => scene with
        {
            Materials = [.. scene.Materials, new("Steel", Vector4.One, scene.Images.Count)], Images = [.. scene.Images, new("Steel", PngFile.Write(Paint(32, 32, 90, 90, 90)))],
        });
        AddPart(null, isPulled: false, out _);
        _kit = _kit.WithPlace("p1", new(X: 1, TurnZ: 30)).WithCopy("p1", isMirrored: true, _workshop.Bones, out var copy);
        _kit = _kit with { Look = _kit.Look.Toggle(copy.Id) };

        var (left, right) = (GetPart(_kit), Assert.Single(_workshop.ShowPart(_kit, null, copy.Id).Model.Parts).Mesh);
        var (box, other) = (Round(GetBox(left.Vertices.Select(vertex => vertex.Position))), Round(GetBox(right.Vertices.Select(vertex => vertex.Position))));
        Assert.Equal((new(-box.Max.X, box.Min.Y, box.Min.Z), new(-box.Min.X, box.Max.Y, box.Max.Z)), other);
        Assert.All(right.Indices.Chunk(3), triangle =>
        {
            // Przód trójkąta patrzy nadal na zewnątrz, tak jak jego normalne.
            Vector3[] corners = [.. triangle.Select(index => right.Vertices[index].Position)];
            Assert.True(Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), right.Vertices[triangle[0]].Normal) > 0);
        });

        var import = _workshop.Compose(_kit, _kit.Look);
        Assert.Single(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(Read(import.Library, Model)));
    }

    [Fact]
    public void New_color_keeps_the_shades_and_the_other_colors()
    {
        // Górna połowa tekstury jest niebieska, z ciemniejszym pasem, a dolna szara.
        var image = Paint(32, 32, 20, 80, 110);
        for (var pixel = 0; pixel < 32 * 32; pixel++)
            if (pixel >= 16 * 32)
                (image.Pixels[pixel * 4], image.Pixels[pixel * 4 + 1], image.Pixels[pixel * 4 + 2]) = (90, 90, 90);
            else if (pixel < 4 * 32)
                (image.Pixels[pixel * 4], image.Pixels[pixel * 4 + 1], image.Pixels[pixel * 4 + 2]) = (55, 40, 10);
        var plate = CreateBox("Plate", 2, new(2, 0, 2.5f), new(0.2f, 0.4f, 0.6f), _ => [new(2, 1)]);
        // Pierwszy trójkąt pokazuje całą niebieską połowę, a drugi całą szarą.
        Vector2[] texture = [new(0, 0.2f), new(1, 0.2f), new(0.5f, 0.45f), new(0, 0.6f), new(1, 0.6f), new(0.5f, 0.9f)];
        plate = plate with { Vertices = [.. plate.Indices.Take(6).Select((index, corner) => plate.Vertices[index] with { Texture = texture[corner] })], Indices = [0, 1, 2, 3, 4, 5] };
        Save(plate, scene => scene with { Materials = [.. scene.Materials, new("Cloth2", Vector4.One, scene.Images.Count)], Images = [.. scene.Images, new("Cloth2", PngFile.Write(image))] });
        AddPart(null, isPulled: false, out _);

        var colors = _workshop.FindColors(_kit, "p1");
        Assert.Equal(["#14506e", "#5a5a5a"], colors.Select(color => color.Color).Order());
        _kit = _kit.WithPart(_kit.Parts[0] with { Dyes = [new("#14506e", "#701f1a")] }).WithCopy("p1", isMirrored: false, _workshop.Bones, out var copy);
        _kit = _kit.WithPart(copy with { Dyes = [new("#14506e", "#33502a")] }) with { Look = _kit.Look.Toggle(copy.Id) };

        var import = _workshop.Compose(_kit, _kit.Look);
        var after = Read(import.Library, Model);
        Assert.Equal(2, import.Files.Keys.Count(path => path.EndsWith(".dds", StringComparison.Ordinal)));
        var (red, green) = (after.Parts[2].Material.Texture!.Levels[0], after.Parts[3].Material.Texture!.Levels[0]);
        AssertColor(red, 10, "#701f1a");
        AssertColor(red, 1, "#38100d");
        AssertColor(red, 24, "#5a5a5a");
        AssertColor(green, 10, "#33502a");

        static void AssertColor(TextureImage image, int row, string expected)
        {
            var i = (row * image.Width + 8) * 4;
            var (color, wanted) = (new Vector3(image.Pixels[i + 2], image.Pixels[i + 1], image.Pixels[i]), KitDye.Parse(expected) * 255);
            Assert.True(Vector3.Distance(color, wanted) < 12, $"Jest {color}, a ma być {wanted}.");
        }
    }

    [Fact]
    public void Part_with_a_texture_from_the_game_gets_its_own_copy_in_a_new_color()
    {
        AddHat();
        var before = _workshop.Compose(_kit, _kit.Look);
        _kit = _kit.WithPart(_kit.Parts[0] with { Dyes = [new(Assert.Single(_workshop.FindColors(_kit, "p1")).Color, "#701f1a")] });

        var after = _workshop.Compose(_kit, _kit.Look);
        // Doszła tylko nowa tekstura. Plik tekstury z gry nie jest w modzie, bo używa jej też ciało.
        Assert.Equal([".(Texture).xdb", ".dds"], after.Files.Keys.Except(before.Files.Keys).Select(path => path[path.IndexOf('.', path.LastIndexOf('/'))..]).Order());
        var (old, model) = (Read(before.Library, Model), Read(after.Library, Model));
        Assert.Equal(old.Parts[0].Material.Texture!.Levels[0].Pixels, model.Parts[0].Material.Texture!.Levels[0].Pixels);
        AssertRed(model.Parts[2].Material.Texture!.Levels[0]);
    }

    [Fact]
    public void Painted_part_of_the_game_changes_only_its_color()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit with { Look = _kit.Look.Choose(head.Slot!, head.Id) };
        Assert.False(_kit.IsCutLocked);
        _kit = _kit.WithPart(head = head with { Dyes = [new(Assert.Single(_workshop.FindColors(_kit, head.Id)).Color, "#701f1a")] });

        var (before, import) = (Read(_library, Model), _workshop.Compose(_kit, _kit.Look));
        var after = Read(import.Library, Model);
        Assert.True(import.CanSave);
        Assert.Equal(["BodyShape", "SwordShape", "Głowa z gry"], after.Parts.Select(part => part.MeshName).Select(name => name == "Glowa_z_gry" ? "Głowa z gry" : name));
        Assert.Equal(GetTriangles(before), GetTriangles(after));
        Assert.Equal(GetEdge(after.Parts[0].Mesh), GetEdge(after.Parts[2].Mesh));
        Assert.Equal(before.Parts[0].Material.Texture!.Levels[0].Pixels, after.Parts[0].Material.Texture!.Levels[0].Pixels);
        AssertRed(after.Parts[2].Material.Texture!.Levels[0]);
        AssertRed(_workshop.Show(_kit, _kit.Look).Model.Parts.Last().Material.Texture!.Levels[0]);
        Assert.Single(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
    }

    [Fact]
    public void Painted_part_follows_the_cut_and_the_hidden_body()
    {
        var (head, torso) = (FindSlot("Głowa"), FindSlot("Tułów"));
        _kit = _kit.WithPainted(head, out var part);
        _kit = _kit with { Look = _kit.Look.Choose(head, part.Id) };
        var count = CountPainted();
        Assert.Equal(_kit.CountTriangles(head), count);

        // Pędzel oddaje całą głowę tułowiowi. Pusta część nie psuje modelu.
        var full = _kit;
        _kit = _kit with { Cut = _workshop.Paint(_kit, Array.IndexOf(_kit.Cut, (byte)_kit.Slots.ToList().FindIndex(slot => slot.Id == head)), 100, _kit.Slots.ToList().FindIndex(slot => slot.Id == torso)) };
        Assert.Equal(0, CountPainted());
        Assert.Equal(GetTriangles(Read(_library, Model)), GetTriangles(_workshop.Show(_kit, _kit.Look).Model));
        Assert.DoesNotContain(_workshop.Compose(_kit, _kit.Look).Notes, note => note.IsProblem);

        // Dodatek, który zasłania głowę, usuwa jej trójkąty tak samo z oryginału i z części w nowym kolorze.
        _kit = full with { Look = new() };
        Save(CreateColumn(0, [(2.5f, 1.1f), (5.5f, 1.1f)], _ => [new(3, 1)], 16));
        var check = _workshop.Check(_kit, File, null, isPulled: false);
        _store.WriteFile(_kit, "p2.glb", check.Content);
        _kit = _kit with { Parts = [part, new("p2", "Helm", null, "p2.glb", check.Triangles) { HidesBody = true }], Look = new KitLook().Toggle("p2") };
        var plain = _workshop.Show(_kit, _kit.Look).Triangles;
        Assert.True(plain < _workshop.Show(_kit.WithPart(_kit.Parts[1] with { HidesBody = false }), _kit.Look).Triangles);
        Assert.Equal(plain, _workshop.Show(_kit, _kit.Look.Choose(head, part.Id)).Triangles);
        Assert.Equal(GetTriangles(_workshop.Show(_kit, _kit.Look).Model), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look.Choose(head, part.Id)).Library, Model)));

        int CountPainted()
        {
            var view = _workshop.Show(_kit, _kit.Look);
            return view.Pieces.Index().Where(piece => piece.Item.Part == part.Id).Sum(piece => view.Model.Parts[piece.Index].Mesh.Indices.Length / 3);
        }
    }

    [Fact]
    public void Fragment_with_its_own_place_on_the_texture_is_painted_alone()
    {
        // Dwie płytki mają na teksturze osobne miejsca, a trzecia to samo co druga, jak lewa i prawa strona ciała.
        var (one, two, three) = (CreatePlate(0, 0.1f), CreatePlate(1, 0.6f), CreatePlate(2, 0.6f));
        var part = one with { Vertices = [.. one.Vertices, .. two.Vertices, .. three.Vertices], Indices = [.. one.Indices, .. two.Indices.Select(index => index + 4), .. three.Indices.Select(index => index + 8)] };
        Save(part, scene => scene with { Materials = [.. scene.Materials, new("Cloth2", Vector4.One, scene.Images.Count)], Images = [.. scene.Images, new("Cloth2", PngFile.Write(Paint(64, 64, 20, 80, 110)))] });
        AddPart(null, isPulled: false, out _);

        var fragments = _workshop.FindFragments(_kit, "p1");
        Assert.Equal([2, 1], fragments.Select(fragment => MathF.Round(fragment.Share * 3)));
        Assert.All(fragments, fragment => Assert.InRange(fragment.Picture.Width, 18, 21));
        var spot = fragments[1].Spot;
        var color = Assert.Single(_workshop.FindColors(_kit, "p1", spot)).Color;
        _kit = _kit.WithPart(_kit.Parts[0] with { Dyes = [new(color, "#33502a"), new(color, "#701f1a") { Spot = spot }] });

        var image = Read(_workshop.Compose(_kit, _kit.Look).Library, Model).Parts[2].Material.Texture!.Levels[0];
        AssertPixel(12, "#701f1a");
        AssertPixel(45, "#33502a");
        // Miejsce kliknięte na modelu wskazuje ten sam fragment, a po zmianie koloru nadal nazywa się on tak samo.
        var view = _workshop.Show(_kit, _kit.Look);
        var number = view.Pieces.Index().First(piece => piece.Item.Part == "p1").Index;
        var again = _workshop.FindFragments(_kit, "p1");
        Assert.Equal(fragments.Select(fragment => fragment.Spot), again.Select(fragment => fragment.Spot));
        Assert.Equal(spot, _workshop.FindFragment(_kit, "p1", again, _workshop.FindSpot(_kit, "p1", view, number, 0))?.Spot);
        Assert.Equal(again[0].Spot, _workshop.FindFragment(_kit, "p1", again, _workshop.FindSpot(_kit, "p1", view, number, 5))?.Spot);

        void AssertPixel(int x, string expected)
        {
            var i = (12 * image.Width + x) * 4;
            var (found, wanted) = (new Vector3(image.Pixels[i + 2], image.Pixels[i + 1], image.Pixels[i]), KitDye.Parse(expected) * 255);
            Assert.True(Vector3.Distance(found, wanted) < 12, $"Jest {found}, a ma być {wanted}.");
        }

        static ImportedPart CreatePlate(float place, float left)
        {
            Vector2[] corners = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
            return new("Plate", "Plate", 2, [.. corners.Select(corner => new ImportedVertex(new(2 + place + 0.5f * corner.X, 0, 2 + 0.5f * corner.Y), -Vector3.UnitY, new(left + 0.3f * corner.X, 0.1f + 0.3f * corner.Y), Vector2.Zero, [new(2, 1)]))], [0, 1, 2, 0, 2, 3], true, false);
        }
    }

    private static void AssertRed(TextureImage image) => Assert.True(image.Pixels[2] > 2 * image.Pixels[1] && image.Pixels[2] > 2 * image.Pixels[0], $"Kolor to {image.Pixels[2]}, {image.Pixels[1]}, {image.Pixels[0]}.");

    [Fact]
    public void Body_disappears_only_where_the_part_covers_it()
    {
        // Rura od połowy nóg do połowy głowy. Tułów jest w niej cały, a nogi i głowa wystają.
        Save(CreateColumn(0, [(0.5f, 1.1f), (4.5f, 1.1f)], _ => [new(2, 1)], 16));
        AddPart(null, isPulled: false, out _);
        var before = _workshop.Show(_kit, _kit.Look);
        _kit = _kit.WithPart(_kit.Parts[0] with { HidesBody = true });
        var after = _workshop.Show(_kit, _kit.Look);

        Assert.InRange(Count(after, "Tułów"), 0, Count(before, "Tułów") / 2);
        Assert.InRange(Count(after, "Głowa"), 1, Count(before, "Głowa"));
        Assert.InRange(Count(after, "Nogi"), 1, Count(before, "Nogi"));
        Assert.Equal(Count(before, "Broń"), Count(after, "Broń"));
        Assert.Equal(GetTriangles(after.Model), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)));
        // Zdjęta część niczego nie ukrywa.
        Assert.Empty(_workshop.Compose(_kit, new()).Files);

        int Count(KitView view, string slot) => view.Pieces.Where(piece => piece.Slot == FindSlot(slot)).Sum(piece => piece.Triangles.Length);
    }

    [Fact]
    public void Bones_and_place_decide_the_group_of_an_addition()
    {
        AddHat();
        Assert.Equal(KitGroup.Head, _workshop.GuessGroup(_kit, "p1"));
        Assert.Equal(KitGroup.Legs, _workshop.GuessGroup(_kit.WithPart(_kit.Parts[0] with { Motion = new(KitMotionKind.Bone, "L_Leg") }), "p1"));

        Assert.Equal(KitGroup.Torso, Guess(new(0, -1, 2.5f), new(1, 0.2f, 1)));
        Assert.Equal(KitGroup.Back, Guess(new(0, 1.2f, 2.5f), new(1, 0.2f, 1)));
        Assert.Equal(KitGroup.Belt, Guess(new(0, 0, 1.7f), new(2.4f, 2.4f, 0.3f)));

        string? Guess(Vector3 center, Vector3 size)
        {
            Save(CreateBox("Plate", 0, center, size, _ => [new(2, 1)]));
            return _workshop.Check(_kit, File, null, false).Group;
        }
    }

    [Fact]
    public void Click_on_the_model_finds_its_bone()
    {
        var view = _workshop.Show(_kit, new());
        var sword = view.Pieces.Index().Single(piece => piece.Item.Slot == FindSlot("Broń")).Index;
        var head = view.Pieces.Index().First(piece => piece.Item.Slot == FindSlot("Głowa")).Index;

        Assert.Equal("Sword", _workshop.FindBone(view, sword, 0));
        Assert.Equal("Head", _workshop.FindBone(view, head, view.Pieces[head].Triangles.Length - 1));
    }

    [Fact]
    public void Look_is_saved_in_the_mod_and_can_be_taken_back()
    {
        AddHat();
        var import = _workshop.Compose(_kit, _kit.Look);
        _game.Exchange.Save(import, _game.Mod, ImportTarget.Everywhere);

        var (library, content) = _game.Open(Unit);
        Assert.Equal(3, content.Parts.Count);
        // Nowy warsztat nadal zaczyna od oryginału z gry, a nie od tego, co jest w modzie.
        var workshop = _designer.Open(library, _kit, _store.GetFolder(_kit));
        Assert.True(workshop.Compose(_kit, _kit.Look).IsInGame);
        Assert.Empty(workshop.Compose(_kit, new()).Files);

        // Drugi wygląd zastępuje pierwszy, zamiast się do niego dokładać.
        _game.Exchange.Save(workshop.Compose(_kit, new KitLook().Choose(FindSlot("Broń"), KitLook.None)), _game.Mod, ImportTarget.Everywhere);
        (library, content) = _game.Open(Unit);
        Assert.Single(content.Parts);

        _game.Exchange.Restore(library, library.GetFile(Model)!);
        Assert.Equal(2, _game.Open(Unit).Content.Parts.Count);
    }

    [Fact]
    public void Brush_moves_triangles_but_never_a_separate_mesh()
    {
        var (head, torso, sword) = (0, 1, _kit.Slots.Count - 1);
        var one = _workshop.Paint(_kit, Array.IndexOf(_kit.Cut, (byte)head), 0, torso);
        Assert.Equal(1, _kit.Cut.Zip(one).Count(pair => pair.First != pair.Second));

        var all = _workshop.Paint(_kit, Array.IndexOf(_kit.Cut, (byte)head), 100, torso);
        Assert.Equal([torso, sword], all.Distinct().Select(slot => (int)slot).Order());
        Assert.Equal(_kit.Cut, _workshop.Paint(_kit, Array.IndexOf(_kit.Cut, (byte)sword), 1, torso));
    }

    [Fact]
    public void Spread_parts_do_not_change_the_result()
    {
        var (still, spread) = (_workshop.Show(_kit, new()), _workshop.Show(_kit, new(), 1));

        Assert.Equal(still.Triangles, spread.Triangles);
        Assert.True(spread.Model.Max.Z > still.Model.Max.Z);
        Assert.Equal(_kit.Slots.Count, spread.Pieces.Select(piece => piece.Slot).Distinct().Count());
    }

    [Fact]
    public void Kit_for_another_mesh_is_refused()
    {
        var error = Assert.Throws<InvalidDataException>(() => _workshop.Show(_kit with { Shape = "inny" }, new()));
        Assert.Contains("inny niż ten, dla którego powstał zestaw", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void File_with_only_the_pattern_has_no_part()
    {
        _workshop.Export(_kit, null, File);
        Assert.Contains("nie ma nowej części", Assert.Throws<InvalidDataException>(() => _workshop.Check(_kit, File, null, false)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Kit_comes_back_from_the_disk()
    {
        AddHat();
        _kit = _kit.WithVariant("Żniwiarz");
        _store.Save(_kit);

        var loaded = Assert.Single(_store.Load(out var problems));
        Assert.Empty(problems);
        Assert.Equal((_kit.Name, _kit.Shape, _kit.Folder), (loaded.Name, loaded.Shape, loaded.Folder));
        Assert.Equal(_kit.Cut, loaded.Cut);
        Assert.True(loaded.Look.IsSame(_kit.Look));
        Assert.True(Assert.Single(loaded.Variants).Look.IsSame(_kit.Look));
        Assert.Equal(_workshop.Show(_kit, _kit.Look).Triangles, _workshop.Show(loaded, loaded.Look).Triangles);
        Assert.False(loaded.IsCutLocked);
        Assert.Equal(2, loaded.Combinations);
        Assert.True(loaded.WithoutPart(loaded.Parts[0].Id).Look.IsOriginal);
    }

    [Fact]
    public void Models_with_the_same_bones_are_found_and_simplified_ones_are_not()
    {
        // Hero ma inne kości, a Captain_LOD te same, ale to uproszczony model z mapy przygody.
        var relative = Assert.Single(_designer.FindRelatives(_library, _kit, TestContext.Current.CancellationToken));

        Assert.Equal((Captain, 5, 5, 1f), (relative.Model.Path, relative.Shared, relative.Bones, relative.Share));
        var back = Assert.Single(_designer.FindRelatives(_library, _kit with { Model = Captain }, TestContext.Current.CancellationToken));
        Assert.Equal((Model, 5, 6), (back.Model.Path, back.Shared, back.Bones));
    }

    [Fact]
    public void Model_from_the_resources_knows_what_each_kit_can_do_with_it()
    {
        Assert.Equal((Model, true, null, (_kit, true, 1f)), Describe(FindUse(Unit)));
        Assert.Equal((Captain, true, null, (_kit, false, 1f)), Describe(FindUse(Captain)));
        // Hero ma inne kości, a uproszczonego modelu nie ma na liście modeli, z których bierze się części.
        Assert.Equal((ExchangeFixture.Model, true, null, (_kit, false, 0f)), Describe(FindUse(Hero)));
        Assert.Equal(("Units/Captain_LOD.(Model).xdb", true, null, (_kit, false, 0f)), Describe(FindUse("Units/Captain_LOD.(Model).xdb")));
        // Ławka nie ma szkieletu, więc nowy zestaw dzieli ją tylko na osobne siatki.
        Assert.Equal((Bench, false, null, (_kit, false, 0f)), Describe(FindUse(Bench)));
        Assert.Single(_designer.CreateKit(_library, _library.GetFile(Bench)!, "Ławka").Slots);
        Assert.Null(FindUse("Units/Cloth.xdb"));

        var game = SaveRedHead();
        Assert.Equal(_designer.FindCopy(game, game.GetFile(Model)!)!.Name, _designer.FindUse(game, game.GetFile(Unit)!, [])!.Copy!.Name);

        KitUse? FindUse(string path) => _designer.FindUse(_library, _library.GetFile(path)!, [_kit]);

        static (string, bool, string?, (ModelKit, bool, float)) Describe(KitUse? use) =>
            (use!.Model.Path, use.HasBones, use.Copy?.Name, (Assert.Single(use.Kits).Kit, use.Kits[0].IsSame, use.Kits[0].Relative?.Share ?? 0));
    }

    [Theory]
    [InlineData(ExchangeFixture.Model)]
    [InlineData(Bench)]
    public void Whole_model_of_the_game_becomes_an_addition(string path)
    {
        // Ławka nie ma szkieletu, a kości Hero nie pasują do tej jednostki.
        var source = Read(_library, path);
        var check = _workshop.Take(_kit, _library.GetFile(path)!);

        Assert.True(check.CanAdd, string.Join(' ', check.Notes.Select(note => note.Text)));
        Assert.Null(check.Slot);
        Assert.Equal(Count(source), check.Triangles);
        var kit = _store.AddPart(_kit, "Cały", null, check.Triangles, check.Content, out var part, check.Group);
        kit = kit with { Look = kit.Look.Toggle(part.Id) };
        var added = _workshop.ShowPart(kit, null, part.Id).Model;
        Assert.Equal(Round(GetBox(source.Parts.SelectMany(piece => piece.Mesh.Vertices).Select(vertex => vertex.Position))),
            Round(GetBox(added.Parts.SelectMany(piece => piece.Mesh.Vertices).Select(vertex => vertex.Position))));

        var (before, after) = (Read(_library, Model), Read(_workshop.Compose(kit, kit.Look).Library, Model));
        Assert.Equal(Count(before) + Count(source), Count(after));
        Assert.Equal(source.Parts.Select(piece => piece.Material.Texture!.Levels[0].Width), after.Parts.Skip(before.Parts.Count).Select(piece => piece.Material.Texture!.Levels[0].Width));

        static int Count(ModelContent model) => model.Parts.Sum(piece => piece.Mesh.Indices.Length) / 3;
    }

    [Fact]
    public void Parts_of_a_bigger_relative_fit_this_body()
    {
        var parts = _workshop.FindParts(_kit, Captain);

        Assert.Equal(["Głowa, Captain", "Tułów, Captain", "Nogi, Captain", "Broń, Captain"], parts.Select(part => part.Part.Name));
        Assert.Equal(_kit.Slots.Select(slot => slot.Id), parts.Select(part => part.Part.Slot));
        Assert.All(parts, part => Assert.Equal((0, ""), (part.OpenPoints, part.Part.File)));
        _kit = _kit with { Parts = [parts[0].Part] };
        _kit = _kit with { Look = new KitLook().Choose(FindSlot("Głowa"), parts[0].Part.Id) };
        var head = Assert.Single(_workshop.ShowPart(_kit, FindSlot("Głowa"), parts[0].Part.Id).Model.Parts);
        // Kapitan jest dwa razy większy, a jego głowa kończy się na 12, czyli tutaj na 6.
        Assert.Equal((new(-1, -1, HeadStart), new(1, 1, 6)), Round(GetBox(head.Mesh.Vertices.Select(vertex => vertex.Position))));

        var after = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        Assert.Equal(GetEdge(after.Parts[0].Mesh), GetEdge(after.Parts[2].Mesh));
        Assert.All(after.Parts[2].Mesh.Vertices, vertex => Assert.Equal(1, vertex.Normal.Length(), 1e-2f));
    }

    [Fact]
    public void Extra_bone_of_a_relative_gives_its_mesh_to_the_one_above()
    {
        var legs = _workshop.FindParts(_kit, Captain).Single(part => part.Part.Slot == FindSlot("Nogi")).Part;
        var mesh = Assert.Single(_workshop.ShowPart(_kit with { Parts = [legs] }, legs.Slot, legs.Id).Model.Parts).Mesh;

        Assert.All(mesh.Vertices.Zip(mesh.Skin).Where(vertex => vertex.First.Position.Z < 1.5f), vertex => Assert.Equal("L_Leg", _workshop.Bones[Assert.Single(ModelExporter.ReadInfluences(vertex.Second)).Joint]));
    }

    [Fact]
    public void Part_from_the_game_uses_its_material_and_a_new_color_keeps_the_rest_of_it()
    {
        var parts = _workshop.FindParts(_kit, Captain).Select(part => part.Part).ToArray();
        _kit = _kit with { Parts = [parts[0], parts[3]] };
        _kit = _kit with { Look = new KitLook().Choose(parts[0].Slot!, parts[0].Id).Choose(parts[3].Slot!, parts[3].Id) };

        // Materiał głowy jest osobnym plikiem, a miecza leży w środku modelu Kapitana, z odwołaniem liczonym od jego folderu.
        var import = _workshop.Compose(_kit, _kit.Look);
        var text = System.Text.Encoding.Latin1.GetString(import.Files[Model]);
        Assert.Equal(2, import.Files.Count);
        Assert.Contains("""<Item href="/Units/Captain/Steel.(Material).xdb#xpointer(/Material)"/>""", text, StringComparison.Ordinal);
        Assert.Contains("""<Texture href="/Units/Rock.xdb#xpointer(/Texture)"/><SpecFactor>0.25</SpecFactor>""", text, StringComparison.Ordinal);
        Assert.All(Read(import.Library, Model).Parts.Skip(1), part => Assert.Equal(32, part.Material.Texture!.Levels[0].Width));

        _kit = _kit.WithPart(parts[0] with { Dyes = [new(Assert.Single(_workshop.FindColors(_kit, parts[0].Id)).Color, "#701f1a")] });
        import = _workshop.Compose(_kit, _kit.Look);
        text = System.Text.Encoding.Latin1.GetString(import.Files[Model]);
        Assert.DoesNotContain("Steel.(Material)", text, StringComparison.Ordinal);
        Assert.Contains("<SpecFactor>0.75</SpecFactor>", text, StringComparison.Ordinal);
        Assert.Single(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
        var pixel = Read(import.Library, Model).Parts.Select(part => part.Material.Texture!.Levels[0].Pixels).First(pixels => pixels[2] > 2 * pixels[1]);
        Assert.True(pixel[2] > 2 * pixel[0]);
        // Plik materiału z gry zostaje nietknięty.
        Assert.DoesNotContain(import.Files.Keys, path => path.Contains("Captain", StringComparison.Ordinal));
    }

    [Fact]
    public void Part_of_a_model_that_has_changed_is_refused()
    {
        var part = _workshop.FindParts(_kit, Captain)[0].Part;
        _kit = _kit with { Parts = [part with { Origin = part.Origin! with { Shape = "inny" } }] };

        Assert.Contains("Weź ją jeszcze raz", Assert.Throws<InvalidDataException>(() => _workshop.ShowPart(_kit, part.Slot, part.Id)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Own_part_of_another_kit_comes_with_its_place_and_goes_back_the_same()
    {
        AddHat();
        _kit = _kit.WithPlace("p1", new(X: 1, Z: 2, SizeX: 2));
        var before = GetPart(_kit);
        var captain = _store.Add(_designer.CreateKit(_library, _library.GetFile(Captain)!, "Kapitan"));
        var workshop = _designer.Open(_library, captain, _store.GetFolder(captain));

        var taken = workshop.Take(captain, _workshop, _kit, "p1");
        Assert.Equal((true, null, before.Indices.Length / 3), (taken.CanAdd, taken.Slot, taken.Triangles));
        captain = _store.AddPart(captain, "Kapelusz", taken.Slot, taken.Triangles, taken.Content, out var part, taken.Group);
        var there = Assert.Single(workshop.ShowPart(captain, null, part.Id).Model.Parts);
        var (small, big) = (GetBox(before.Vertices.Select(vertex => vertex.Position)), GetBox(there.Mesh.Vertices.Select(vertex => vertex.Position)));
        Assert.Equal(Round((small.Min * 2, small.Max * 2)), Round(big));
        // Kapelusz ma teksturę z gry, której Kapitan nie używa, więc niesie ją ze sobą.
        Assert.Equal(16, there.Material.Texture!.Levels[0].Width);

        var back = _workshop.Take(_kit, workshop, captain, part.Id);
        _kit = _store.AddPart(_kit, "Z powrotem", back.Slot, back.Triangles, back.Content, out part, back.Group);
        Assert.Equal(Round(small), Round(GetBox(Assert.Single(_workshop.ShowPart(_kit, null, part.Id).Model.Parts).Mesh.Vertices.Select(vertex => vertex.Position))));
    }

    [Fact]
    public void Part_from_another_unit_has_no_file_in_the_kit()
    {
        var part = _workshop.FindParts(_kit, Captain)[0].Part;
        _kit = _kit with { Parts = [part] };
        _store.Save(_kit);

        var loaded = Assert.Single(_store.Load(out var problems));
        Assert.Empty(problems);
        Assert.True(part.Origin!.IsSame(loaded.Parts[0].Origin));
        Assert.Equal(["zestaw.json"], Directory.EnumerateFiles(_store.GetFolder(_kit)).Select(Path.GetFileName));
        Assert.Null(_store.FindSame(_kit, part.Slot, [1]));
        _store.Remove(_kit);
        Assert.False(Directory.Exists(_store.GetFolder(_kit)));
    }

    [Fact]
    public void Kit_from_the_mod_keeps_that_version_after_it_is_gone()
    {
        var original = _library.GetFile(Model)!;
        Assert.Null(_designer.FindCopy(_library, original));
        var game = SaveRedHead();
        var model = Read(game, Model);
        var copy = _designer.FindCopy(game, game.GetFile(Model)!)!;
        Assert.Equal(copy.Name, _designer.FindCopy(game, original)!.Name);

        var kit = _store.Add(_designer.CreateKit(game, original, "Nowy", copy), copy);
        Assert.Equal((copy.Name, true), (kit.Copy, System.IO.File.Exists(Path.Combine(_store.GetFolder(kit), copy.Name))));
        var workshop = _designer.Open(game, kit, _store.GetFolder(kit));
        // Głowa jest w modzie osobną siatką, więc ma miejsce w całości.
        Assert.Equal([("Tułów", false), ("Nogi", false), ("Broń", true), ("Glowa_z_gry", true)], kit.Slots.Select(slot => (slot.Name, slot.IsWhole)));
        Assert.Equal(kit.Slots, workshop.Propose().Slots);
        Assert.Equal(kit.Cut, workshop.Propose().Cut);
        Assert.True(workshop.Compose(kit, new()).IsInGame);
        // Do porównania służy zawsze model z gry, a nie wersja, od której zaczyna zestaw.
        Assert.Equal(GetTriangles(Read(_library, Model)), GetTriangles(workshop.Original));
        Assert.NotEqual(model.Parts.Count, workshop.Original.Parts.Count);

        // W grze bez moda ten sam wygląd trzeba zapisać od nowa, razem z teksturą.
        workshop = _designer.Open(_library, _store.Load(out _).Single(known => known.Name == "Nowy"), _store.GetFolder(kit));
        var import = workshop.Compose(kit, new());
        Assert.Equal((true, false), (import.CanSave, import.IsInGame));
        Assert.Single(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
        var saved = Read(import.Library, Model);
        Assert.Equal(GetTriangles(model), GetTriangles(saved));
        AssertRed(saved.Parts[2].Material.Texture!.Levels[0]);

        // Bez głowy czerwona tekstura jest już niepotrzebna.
        import = workshop.Compose(kit, new KitLook().Choose(kit.Slots[3].Id, KitLook.None));
        Assert.DoesNotContain(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));

        _store.Remove(kit);
        Assert.False(Directory.Exists(_store.GetFolder(kit)));
    }

    [Fact]
    public void Next_look_saved_over_the_mod_does_not_change_the_kit_that_came_from_it()
    {
        var game = SaveRedHead();
        var copy = _designer.FindCopy(game, game.GetFile(Model)!)!;
        var kit = _store.Add(_designer.CreateKit(game, game.GetFile(Model)!, "Nowy", copy), copy);
        var before = GetTriangles(Read(game, Model));
        _game.Exchange.Save(_designer.Open(game, kit, _store.GetFolder(kit)).Compose(kit, new KitLook().Choose(kit.Slots.Single(slot => slot.Name == "Broń").Id, KitLook.None)), _game.Mod, ImportTarget.Everywhere);

        game = _game.Load();
        Assert.True(GetTriangles(Read(game, Model)).Count < before.Count);
        Assert.NotEqual(copy.Name, _designer.FindCopy(game, game.GetFile(Model)!)!.Name);
        Assert.Equal(before, GetTriangles(_designer.Open(game, kit, _store.GetFolder(kit)).Show(kit, new()).Model));

        // Tekstury wersji, od której zaczął zestaw, zostają w modzie także po następnych zapisach.
        for (var i = 0; i < 2; i++)
        {
            Assert.All(Read(game, Model).Parts, part => Assert.NotNull(part.Material.Texture));
            _game.Exchange.Save(_designer.Open(game, kit, _store.GetFolder(kit)).Compose(kit, new KitLook().Choose(kit.Slots[i].Id, KitLook.None)), _game.Mod, ImportTarget.Everywhere);
            game = _game.Load();
        }
        Assert.All(Read(game, Model).Parts, part => Assert.NotNull(part.Material.Texture));

        _game.Exchange.Restore(game, game.GetFile(Model)!);
        Assert.Null(_designer.FindCopy(_game.Load(), _library.GetFile(Model)!));
    }

    [Fact]
    public void Parts_of_a_model_from_the_mod_bring_their_own_textures()
    {
        var game = SaveRedHead();
        var token = TestContext.Current.CancellationToken;
        // Zestaw od oryginału może brać z nowej wersji tej samej jednostki, a zestaw od nowej wersji z oryginału.
        var rows = _designer.FindRelatives(game, _kit, token);
        Assert.Equal([(Captain, false), (Model, true)], rows.Select(row => (row.Model.Path, row.Copy is not null)).Order());
        var copy = rows.Single(row => row.Copy is not null).Copy!;
        Assert.Equal([(Captain, false), (Model, false)], _designer.FindRelatives(game, _kit with { Copy = copy.Name }, token).Select(row => (row.Model.Path, row.Copy is not null)).Order());

        var head = _designer.Open(game, _kit, _store.GetFolder(_kit)).FindParts(_kit, Model, copy).Single(part => part.Part.IsAddition);
        Assert.Equal((0, "Glowa_z_gry, Guard z moda", copy.Name), (head.OpenPoints, head.Part.Name, head.Part.Origin!.Copy));
        _store.WriteCopy(_kit, copy);
        _kit = _kit with { Parts = [head.Part], Look = new KitLook().Choose(FindSlot("Głowa"), KitLook.None).Toggle(head.Part.Id) };
        _store.Save(_kit);
        _kit = Assert.Single(_store.Load(out _));
        Assert.Equal([copy.Name], _kit.Files);
        Assert.Empty(_kit.WithoutPart(head.Part.Id).Files);

        // Mod może zniknąć, a część i tak ma swoją teksturę.
        var import = _designer.Open(_library, _kit, _store.GetFolder(_kit)).Compose(_kit, _kit.Look);
        Assert.Single(import.Files.Keys, path => path.EndsWith(".dds", StringComparison.Ordinal));
        AssertRed(Read(import.Library, Model).Parts.Last().Material.Texture!.Levels[0]);

        System.IO.File.Delete(Path.Combine(_store.GetFolder(_kit), copy.Name));
        Assert.Contains(copy.Name, Assert.Throws<InvalidDataException>(() => _designer.Open(_library, _kit, _store.GetFolder(_kit)).ShowPart(_kit, head.Part.Slot, head.Part.Id)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Details_on_the_weapon_belong_to_it_and_a_dense_mesh_does_not_make_scraps_of_the_body()
    {
        // Jedna siatka z detalami: gęsta osłona tułowia i owijki, które trzyma kość miecza.
        Save(CreateColumn(0, [.. Enumerable.Range(0, 60).Select(ring => (1.6f + ring * 0.03f, 1.1f))], z => [new(z < 2.7f ? 2 : 4, 1)], 8));
        AddPart(null, isPulled: false, out _);
        _game.Exchange.Save(_workshop.Compose(_kit, _kit.Look), _game.Mod, ImportTarget.Everywhere);
        var game = _game.Load();

        var kit = _designer.CreateKit(game, _library.GetFile(Model)!, "Nowy", _designer.FindCopy(game, _library.GetFile(Model)!));

        Assert.Equal(["Głowa", "Tułów", "Nogi", "Broń"], kit.Slots.Select(slot => slot.Name));
        var counts = kit.Slots.Select(slot => kit.CountTriangles(slot.Id)).ToArray();
        Assert.Equal((18, 8), (counts[0], counts[2]));
        Assert.True(counts[1] > 16 + 160);
        Assert.True(counts[3] > 12 + 160);
        Assert.Equal(_kit.Cut.Length + 59 * 16 + 6, counts.Sum());
    }

    [Fact]
    public void Weapon_and_shield_in_the_mesh_of_the_body_are_separate_places()
    {
        const string brute = "Units/Brute.(Model).xdb";
        _game.AddText(brute, $"""
            <Model><Materials><Item href="Rock.(Material).xdb#xpointer(/Material)"/></Materials>
            <Geometry href="#n:inline(Geometry)" id="brute1"><Geometry><uid>{Id}a</uid><NumMeshes>1</NumMeshes>
              <MaterialQuantities><Item>1</Item></MaterialQuantities><MeshNames><Item>BodyShape</Item></MeshNames></Geometry></Geometry>
            <Skeleton href="#n:inline(Skeleton)" id="brute2"><Skeleton><uid>{Id}b</uid></Skeleton></Skeleton></Model>
            """);
        // Drzewce trzyma osobna kość pod mieczem, a kolec na plecach (spike) to nie pika (pike).
        var body = Join(CreateColumn(0, [(0, 1), (1, 1), (2, 1), (HeadStart, 1), (4, 1), (5, 0.5f)], z => [new(z < 1.5f ? 1 : z < 3.5f ? 2 : 3, 1)]),
            CreateBox("Sword", 0, new(3, 0, 2), Vector3.One, _ => [new(4, 1)]), CreateBox("Grip", 0, new(3, 0, 3), Vector3.One / 2, _ => [new(5, 1)]),
            CreateBox("Shield", 0, new(-3, 0, 2), Vector3.One, _ => [new(6, 1)]), CreateBox("Spike", 0, new(0, 3, 2), Vector3.One, _ => [new(7, 1)]));
        _game.Game.AddLoose($"bin/Geometries/{Id}a", GeometryWriter.Write(Envelope(Block(2, [])), new Dictionary<(int, int), GamePart>(),
            [PartBuilder.Build(body, [], [.. Enumerable.Repeat(-1, body.Indices.Length)], true, out _)]));
        _game.Game.AddLoose($"bin/Skeletons/{Id}b", GrannyWriter.WriteSkeleton(null, new("Brute",
        [
            new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity),
            new("L_Leg", 0, Place(0, 0, 0), Matrix4x4.Identity),
            new("Spine", 0, Place(0, 0, 2), Matrix4x4.CreateTranslation(0, 0, -2)),
            new("Head", 2, Place(0, 0, 2), Matrix4x4.CreateTranslation(0, 0, -4)),
            new("Sword", 0, Place(3, 0, 2), Matrix4x4.CreateTranslation(-3, 0, -2)),
            new("Grip", 4, Place(0, 0, 1), Matrix4x4.CreateTranslation(-3, 0, -3)),
            new("Shield", 2, Place(-3, 0, 0), Matrix4x4.CreateTranslation(3, 0, -2)),
            new("Spike", 2, Place(0, 3, 0), Matrix4x4.CreateTranslation(0, -3, -2)),
        ])));
        var game = _game.Load();
        var kit = _store.Add(_designer.CreateKit(game, game.GetFile(brute)!, "Osiłek"));

        Assert.Equal([("Głowa", false), ("Tułów", false), ("Nogi", false), ("Broń", true), ("Tarcza", true)], kit.Slots.Select(slot => (slot.Name, slot.IsWhole)));
        Assert.Equal([18, 16 + 12, 8, 24, 12], kit.Slots.Select(slot => kit.CountTriangles(slot.Id)));

        // Bez broni zostaje całe ciało, a broń pasuje na miejsce broni, która u innej jednostki ma osobną siatkę.
        var workshop = _designer.Open(game, kit, _store.GetFolder(kit));
        var without = Read(workshop.Compose(kit, new KitLook().Choose(kit.Slots[3].Id, KitLook.None)).Library, brute);
        Assert.Equal(18 + 28 + 8 + 12, without.Parts.Sum(part => part.Mesh.Indices.Length) / 3);
        Assert.Equal((FindSlot("Broń"), 24), _designer.Open(game, _kit, _store.GetFolder(_kit)).FindParts(_kit, brute).Where(part => part.Part.Name.StartsWith("Broń", StringComparison.Ordinal))
            .Select(part => (part.Part.Slot, part.Part.Triangles)).Single());
        Assert.Equal(kit.Slots[3].Id, workshop.FindParts(kit, Model).Single(part => part.Part.Name.StartsWith("Broń", StringComparison.Ordinal)).Part.Slot);

        static ImportedPart Join(params ImportedPart[] parts)
        {
            var (vertices, indices) = (new List<ImportedVertex>(), new List<int>());
            foreach (var part in parts)
            {
                indices.AddRange(part.Indices.Select(index => index + vertices.Count));
                vertices.AddRange(part.Vertices);
            }
            return parts[0] with { Vertices = [.. vertices], Indices = [.. indices] };
        }
    }

    [Fact]
    public void Nearest_place_of_a_dense_body_is_the_same_as_checked_one_by_one()
    {
        var random = new Random(5);
        (Vector3 Position, Vector3 Normal)[] corners = [.. Enumerable.Range(0, 400).SelectMany(_ =>
        {
            var center = Pick() * 10;
            return Enumerable.Range(0, 3).Select(_ => (center + Pick(), Vector3.UnitZ));
        })];
        // Bliźniaki: z dwóch trójkątów w tym samym miejscu wygrywa pierwszy.
        corners = [.. corners, .. corners];
        var body = new BodySurface(corners);
        var single = corners.Chunk(3).Select(triangle => new BodySurface(triangle)).ToArray();

        for (var i = 0; i < 200; i++)
        {
            var place = Pick() * 14;
            var expected = Enumerable.Range(0, single.Length).MinBy(triangle => Math.Abs(single[triangle].Measure(place, out _)));
            Assert.Equal((expected, single[expected].FindNearest(place).Share), body.FindNearest(place));
        }

        Vector3 Pick() => new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) - new Vector3(0.5f);
    }

    /// <summary>Gra z modem, w którym ta jednostka ma czerwoną głowę.</summary>
    private IResourceLibrary SaveRedHead()
    {
        var kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        kit = kit with { Look = kit.Look.Choose(head.Slot!, head.Id) };
        kit = kit.WithPart(head with { Dyes = [new(Assert.Single(_workshop.FindColors(kit, head.Id)).Color, "#701f1a")] });
        _game.Exchange.Save(_workshop.Compose(kit, kit.Look), _game.Mod, ImportTarget.Everywhere);
        return _game.Load();
    }

    /// <summary>Ulepszenie strażnika: dwa razy większe, z wyższą głową, dodatkową kością w nodze i dwoma własnymi materiałami.</summary>
    private void AddCaptain()
    {
        foreach (var name in new[] { Captain, "Units/Captain_LOD.(Model).xdb" })
        {
            // Identyfikatory obiektów w środku plików są w grze niepowtarzalne.
            _game.AddText(name, $"""
                <Model><Materials>
                  <Item href="Captain/Steel.(Material).xdb#xpointer(/Material)"/>
                  <Item href="#n:inline(Material)" id="{name}1"><Material><Texture href="Rock.xdb#xpointer(/Texture)"/><SpecFactor>0.25</SpecFactor></Material></Item>
                </Materials>
                <Geometry href="#n:inline(Geometry)" id="{name}2"><Geometry><uid>{Id}5</uid><NumMeshes>2</NumMeshes>
                  <MaterialQuantities><Item>1</Item><Item>1</Item></MaterialQuantities><MeshNames><Item>BodyShape</Item><Item>SwordShape</Item></MeshNames></Geometry></Geometry>
                <Skeleton href="#n:inline(Skeleton)" id="{name}3"><Skeleton><uid>{Id}6</uid></Skeleton></Skeleton></Model>
                """);
        }
        _game.AddText("Units/Captain/Steel.(Material).xdb", "<Material><Texture href=\"/Units/Rock.xdb#xpointer(/Texture)\"/><SpecFactor>0.75</SpecFactor></Material>");
        var body = PartBuilder.Build(CreateColumn(0, [(0, 2), (2, 2), (4, 2), (2 * HeadStart, 2), (8, 2), (12, 1)], z => [new(z < 1 ? 5 : z < 3 ? 1 : z < 7 ? 2 : 3, 1)]), [], [.. Enumerable.Repeat(-1, 5 * 24 + 6)], true, out _);
        var sword = PartBuilder.Build(CreateBox("SwordShape", 1, new(6, 0, 5), new(2, 2, 4), _ => [new(4, 1)]), [], [.. Enumerable.Repeat(-1, 36)], true, out _);
        _game.Game.AddLoose($"bin/Geometries/{Id}5", GeometryWriter.Write(Envelope(Block(2, [])), new Dictionary<(int, int), GamePart>(), [body, sword]));
        _game.Game.AddLoose($"bin/Skeletons/{Id}6", GrannyWriter.WriteSkeleton(null, new("Captain",
        [
            new("Root", -1, Place(0, 0, 0), Matrix4x4.Identity),
            new("L_Leg", 0, Place(0, 0, 0), Matrix4x4.Identity),
            new("Spine", 0, Place(0, 0, 4), Matrix4x4.CreateTranslation(0, 0, -4)),
            new("Head", 2, Place(0, 0, 4), Matrix4x4.CreateTranslation(0, 0, -8)),
            new("Sword", 0, Place(6, 0, 4), Matrix4x4.CreateTranslation(-6, 0, -4)),
            new("L_Ankle", 1, Place(0, 0, 1), Matrix4x4.CreateTranslation(0, 0, -1)),
        ])));
    }

    private MeshPart GetPart(ModelKit kit) => Assert.Single(_workshop.ShowPart(kit, null, "p1").Model.Parts).Mesh;

    private static (Vector3 Min, Vector3 Max) GetBox(IEnumerable<Vector3> places) => (places.Aggregate(Vector3.Min), places.Aggregate(Vector3.Max));

    private static (Vector3 Min, Vector3 Max) Round((Vector3 Min, Vector3 Max) box) => (Vector3.Round(box.Min * 100) / 100, Vector3.Round(box.Max * 100) / 100);

    private string FindSlot(string name) => _kit.Slots.Single(slot => slot.Name == name).Id;

    private void AddHat()
    {
        Save(CreateBox("Hat", 0, new(0, 0, 5.5f), new(3, 3, 0.2f), _ => [new(3, 1)]));
        AddPart(null, isPulled: false, out _);
    }

    private void AddPart(string? slot, bool isPulled, out PartCheck check)
    {
        check = _workshop.Check(_kit, File, slot is null ? null : FindSlot(slot), isPulled);
        Assert.True(check.CanAdd);
        var part = new KitPart("p1", "Czesc", check.Slot, "p1.glb", check.Triangles);
        _store.WriteFile(_kit, part.File, check.Content);
        _kit = _kit with { Parts = [part] };
        _kit = _kit with { Look = part.IsAddition ? new KitLook().Toggle(part.Id) : new KitLook().Choose(part.Slot!, part.Id) };
    }

    /// <summary>Robi to, co użytkownik w edytorze: do pliku z wzorem dodaje swoją część.</summary>
    private void Save(ImportedPart part, Func<GltfScene, GltfScene>? edit = null)
    {
        _workshop.Export(_kit, null, File);
        var scene = GltfReader.Read(System.IO.File.ReadAllBytes(File));
        var changed = scene with
        {
            Nodes = [.. scene.Nodes, new(part.Node, 0, GltfTransform.Identity, scene.Meshes.Count, part.Vertices.Any(vertex => vertex.Skin.Length > 0) ? 0 : -1)],
            Meshes = [.. scene.Meshes, new(part.Node, [PartReader.ToPrimitive(part, part.Material)])],
        };
        System.IO.File.WriteAllBytes(File, GltfWriter.Write(edit?.Invoke(changed) ?? changed));
    }

    /// <summary>Bryła z obręczy jedna nad drugą, u góry zamknięta. Wierzchołki obręczy są wspólne dla obu pięter.</summary>
    private static ImportedPart CreateColumn(int material, (float Z, float Radius)[] rings, Func<float, GltfInfluence[]> getSkin, int sides = 4)
    {
        var (vertices, indices) = (new List<ImportedVertex>(), new List<int>());
        foreach (var (z, radius) in rings)
            for (var side = 0; side < sides; side++)
            {
                var (y, x) = MathF.SinCos(side * MathF.Tau / sides);
                vertices.Add(new(new(x * radius, y * radius, z), new(x, y, 0), new((float)side / sides, z / 8), Vector2.Zero, getSkin(z)));
            }
        for (var ring = 0; ring + 1 < rings.Length; ring++)
            for (var side = 0; side < sides; side++)
            {
                var (a, b) = (ring * sides + side, ring * sides + (side + 1) % sides);
                indices.AddRange([a, b, b + sides, a, b + sides, a + sides]);
            }
        for (var side = 1; side + 1 < sides; side++)
            indices.AddRange([(rings.Length - 1) * sides, (rings.Length - 1) * sides + side, (rings.Length - 1) * sides + side + 1]);
        return new("BodyShape", "BodyShape", material, [.. vertices], [.. indices], true, false);
    }

    private static List<string> GetTriangles(ModelContent model) => [.. model.Parts.SelectMany(part => part.Mesh.Indices.Chunk(3).Select(triangle =>
        string.Join(' ', triangle.Select(index => $"{part.Mesh.Vertices[index]} {part.Mesh.Skin[index]}").Order(StringComparer.Ordinal)))).Order(StringComparer.Ordinal)];

    private static HashSet<(Vector3, SkinWeights)> GetEdge(MeshPart mesh)
    {
        var rim = FindRim(mesh);
        return [.. mesh.Vertices.Zip(mesh.Skin).Where(vertex => vertex.First.Position.Z == HeadStart && rim.Contains(vertex.First.Position)).Select(vertex => (vertex.First.Position, vertex.Second))];
    }

    [Fact]
    public void Click_takes_a_loose_piece_with_the_button_on_it_and_leaves_the_belt()
    {
        AddBelt();
        var (view, all) = (_workshop.Show(_kit, _kit.Look), Enumerable.Range(0, 48).ToArray());

        // Pierwsze 12 trójkątów to pas, potem sakiewka, guzik na niej i klamra na pasie.
        var pouch = Find(12);
        Assert.Equal(all[12..36], pouch.Order());
        Assert.Equal((48, false), (_workshop.CheckPiece(_kit, "p1", pouch).Total, _workshop.CheckPiece(_kit, "p1", pouch).IsJoined));
        Assert.Equal(all[24..36], Find(24).Order());
        // Pas zajmuje prawie całą część, więc kliknięcie bierze tylko jego ścianę, która na teksturze leży osobno.
        Assert.Equal([0, 1], Find(0).Order());
        Assert.True(_workshop.CheckPiece(_kit, "p1", Find(0)).IsJoined);
        Assert.Equal([12], Find(12, PieceReach.Brush).Order());
        Assert.Equal(all, Find(12, PieceReach.Material).Order());

        IReadOnlySet<int> Find(int number, PieceReach reach = PieceReach.Piece)
        {
            var (index, piece) = view.Pieces.Index().Single(piece => piece.Item.Part == "p1");
            return _workshop.FindPiece(_kit, "p1", view, index, Array.IndexOf(piece.Numbers, number), reach);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Piece_of_a_placed_part_becomes_an_addition_exactly_where_it_was(bool isMirrored)
    {
        AddBelt();
        _kit = _kit.WithPart(_kit.Parts[0] with { IsMirrored = isMirrored, Place = new(X: 0.5f, Z: 1, TurnZ: 30, TurnX: 10, SizeX: 1.5f, Size: 0.8f) });
        var before = RoundTriangles(_workshop.Show(_kit, _kit.Look).Model);
        var pouch = Enumerable.Range(12, 24).ToHashSet();

        var kit = _workshop.DetachPiece(_kit, "p1", pouch, "Sakiewka", out var addition);
        Assert.Equal(("p1.glb", 24, 24), (addition.File, addition.Triangles, kit.FindPart("p1")!.Triangles));
        Assert.Equal(before, RoundTriangles(_workshop.Show(kit, kit.Look.Toggle(addition.Id)).Model));
        Assert.Equal(before.Count - 24, _workshop.Show(kit, kit.Look).Triangles);
        Assert.Equal(before.Count - 24, _workshop.Show(_workshop.RemovePiece(_kit, "p1", pouch), _kit.Look).Triangles);

        var restored = _workshop.RestorePieces(kit, "p1");
        Assert.Equal(48, restored.FindPart("p1")!.Triangles);
        Assert.Equal(before, RoundTriangles(_workshop.Show(restored, restored.Look).Model));
    }

    [Fact]
    public void Piece_of_the_game_model_stays_a_recipe_without_a_file()
    {
        var slot = FindSlot("Głowa");
        var before = GetTriangles(Read(_library, Model));
        _kit = _kit.WithPainted(slot, out var head);
        var view = _workshop.Show(_kit, new());
        var (index, piece) = view.Pieces.Index().Single(piece => piece.Item.Slot == slot);
        var top = _workshop.FindPiece(_kit, head.Id, view, index, piece.Numbers.Length - 1, PieceReach.Brush, 0.1f);
        Assert.InRange(top.Count, 1, head.Triangles - 1);
        Assert.True(_workshop.CheckPiece(_kit, head.Id, top).IsJoined);

        _kit = _workshop.DetachPiece(_kit, head.Id, top, "Czubek", out var cap);
        Assert.Equal("", cap.File);
        Assert.NotNull(cap.Origin);
        _kit = _kit with { Look = new KitLook().Choose(slot, head.Id) };
        Assert.Equal(before.Count - top.Count, _workshop.Show(_kit, _kit.Look).Triangles);
        Assert.Subset(before.ToHashSet(), GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)).ToHashSet());
        _kit = _kit with { Look = _kit.Look.Toggle(cap.Id) };
        Assert.Equal(before, GetTriangles(Read(_workshop.Compose(_kit, _kit.Look).Library, Model)));

        // To samo po odczytaniu zestawu z dysku.
        _store.Save(_kit);
        var loaded = Assert.Single(_store.Load(out _));
        Assert.Equal(before.Count, _designer.Open(_library, loaded, _store.GetFolder(loaded)).Show(loaded, loaded.Look).Triangles);
    }

    [Fact]
    public void Marked_piece_has_its_own_color_in_the_view_and_nowhere_else()
    {
        AddBelt();
        var mark = new KitMark(null, "p1", Enumerable.Range(12, 24).ToHashSet(), Vector3.UnitZ);
        var (plain, marked) = (_workshop.Show(_kit, _kit.Look), _workshop.Show(_kit, _kit.Look, mark: mark));

        Assert.Equal(GetTriangles(plain.Model), GetTriangles(marked.Model));
        Assert.Equal(plain.Pieces.Count + 1, marked.Pieces.Count);
        // Kliknięcie wyróżnionego kawałka nadal mówi, które to trójkąty.
        Assert.Contains(marked.Pieces, piece => piece.Part == "p1" && mark.Triangles.SetEquals(piece.Numbers));
        Assert.Equal(GetTriangles(plain.Model), GetTriangles(_workshop.Show(_kit, _kit.Look).Model));
    }

    [Fact]
    public void New_finish_is_the_same_in_the_view_and_in_the_mod()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit with { Look = _kit.Look.Choose(head.Slot!, head.Id) };
        Assert.Equal((0f, 0f, false, 1f), _workshop.FindFinish(_kit, head.Id) is var plain ? (plain.Gloss, plain.Mirror, plain.IsGlowing, plain.Opacity) : default);
        var before = Read(_library, Model).Parts[0].Material;

        foreach (var finish in new KitFinish[] { new(Gloss: 0.5f, Sharpness: 1), new(Mirror: 0.4f), new(IsGlowing: true), new(Opacity: 0.5f), new(1, 0, 0.3f, true, 0.8f) })
        {
            var kit = _kit.WithPart(head with { Finish = finish });
            var import = _workshop.Compose(kit, kit.Look);
            Assert.True(import.CanSave);
            var (shown, model) = (_workshop.Show(kit, kit.Look).Model.Parts.Last().Material, Read(import.Library, Model));
            var saved = model.Parts.Last().Material;

            Assert.Equal((shown.MetalMirror, shown.DielMirror, shown.IsSelfLit, shown.Alpha, shown.Gloss is null), (saved.MetalMirror, saved.DielMirror, saved.IsSelfLit, saved.Alpha, saved.Gloss is null));
            Assert.Equal(shown.Texture!.Levels[0].Pixels, saved.Texture!.Levels[0].Pixels);
            Assert.Equal((finish.Gloss is not null, finish.Mirror ?? 0, finish.IsGlowing == true, finish.Opacity is null ? MaterialAlpha.Opaque : MaterialAlpha.Transparent), (saved.Gloss is not null, saved.MetalMirror, saved.IsSelfLit, saved.Alpha));
            if (finish.Gloss is not null)
                Assert.Equal((finish.Sharpness == 1 ? 32 : 8, shown.SpecFactor), (saved.SpecFactor, saved.SpecFactor));
            if (finish.Opacity is { } opacity)
                Assert.InRange(saved.Texture.Levels[0].Pixels[3], opacity * 255 - 9, opacity * 255 + 9);
            // Ciało ma ten sam materiał z gry i zostaje przy nim.
            Assert.Equal((before.MetalMirror, before.IsSelfLit, before.Alpha, before.SpecFactor), model.Parts[0].Material is var body ? (body.MetalMirror, body.IsSelfLit, body.Alpha, body.SpecFactor) : default);
            Assert.Equal(before.Texture!.Levels[0].Pixels, model.Parts[0].Material.Texture!.Levels[0].Pixels);
        }
    }

    [Fact]
    public void Own_texture_goes_to_the_mod_and_a_new_color_lies_on_it()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit with { Look = _kit.Look.Choose(head.Slot!, head.Id) };
        var texture = Assert.Single(_workshop.FindTextures(_kit, head.Id));
        Assert.False(texture.IsOwn);
        // Zapisany obraz jest taki, jak na modelu, a wczytany bez zmian niczego nie zmienia.
        Assert.Equal(Read(_library, Model).Parts[0].Material.Texture!.Levels[0].Pixels, PngFile.Read(_workshop.WriteTexture(_kit, head.Id, texture.Material)).Pixels);
        Assert.Contains("PNG", Assert.Throws<InvalidDataException>(() => _workshop.ReadTexture([1, 2, 3])).Message, StringComparison.Ordinal);

        // Gra przyjmuje boki, które są potęgą dwójki.
        var content = _workshop.ReadTexture(PngFile.Write(Paint(60, 60, 20, 80, 110)));
        _kit = _kit.WithPart(head = head with { Textures = [_store.AddTexture(_kit, texture.Material, content)] });
        var own = Assert.Single(_workshop.FindTextures(_kit, head.Id));
        Assert.Equal((64, 64, true), (own.Width, own.Height, own.IsOwn));
        var model = Read(_workshop.Compose(_kit, _kit.Look).Library, Model);
        Assert.Equal(64, model.Parts.Last().Material.Texture!.Levels[0].Width);
        Assert.NotEqual(64, model.Parts[0].Material.Texture!.Levels[0].Width);

        var color = Assert.Single(_workshop.FindColors(_kit, head.Id)).Color;
        _kit = _kit.WithPart(head with { Dyes = [new(color, "#701f1a")] });
        AssertRed(Read(_workshop.Compose(_kit, _kit.Look).Library, Model).Parts.Last().Material.Texture!.Levels[0]);
        AssertRed(PngFile.Read(_workshop.WriteTexture(_kit, head.Id, texture.Material)));

        // Po starcie programu zostaje tylko ta tekstura, której używa część.
        var old = _store.AddTexture(_kit, texture.Material, PngFile.Write(Paint(8, 8, 1, 2, 3)));
        _store.Save(_kit);
        var loaded = Assert.Single(_store.Load(out _));
        Assert.Equal(head.Textures, loaded.FindPart(head.Id)!.Textures);
        Assert.True(System.IO.File.Exists(Path.Combine(_store.GetFolder(_kit), old.File)));
        _store.RemoveOldTextures(loaded);
        Assert.True(System.IO.File.Exists(Path.Combine(_store.GetFolder(_kit), head.Textures[0].File)));
        Assert.False(System.IO.File.Exists(Path.Combine(_store.GetFolder(_kit), old.File)));
    }

    [Fact]
    public void Bigger_head_grows_with_its_hat_and_leaves_no_gap()
    {
        // Strażnik nie ma rąk, a jego jedyna noga nie ma własnego stawu.
        Assert.Equal(new(true, false, false, false, false, false), _workshop.Regions);
        Save(CreateColumn(0, [(HeadStart, 1), (4, 2), (6, 1)], z => z > 3.5f ? [new(3, 1)] : [new(2, 1)]));
        AddPart("Głowa", isPulled: false, out _);
        var (look, before) = (_kit.Look with { Proportions = new(Head: 1.5f) }, _workshop.Show(_kit, _kit.Look));

        var import = _workshop.Compose(_kit, look);
        var (view, model) = (_workshop.Show(_kit, look), Read(import.Library, Model));
        Assert.True(import.CanSave);
        // Głowa zaczyna się na wysokości 4, więc czubek z 6 idzie na 7, a połowa jej szerokości z 2 na 3.
        Assert.Equal(7, model.Max.Z, 1e-3f);
        Assert.Equal(3, model.Parts.Last().Mesh.Vertices.Max(vertex => MathF.Abs(vertex.Position.X)), 1e-3f);
        Assert.Equal(GetEdge(model.Parts[0].Mesh), GetEdge(model.Parts.Last().Mesh));
        Assert.Equal(RoundTriangles(view.Model), RoundTriangles(model));
        Assert.Equal(before.Triangles, view.Triangles);
        // Miecz i kości są bez zmian.
        Assert.Equal(Read(_library, Model).Parts[1].Mesh.Vertices, model.Parts[1].Mesh.Vertices);
        Assert.DoesNotContain(import.Files.Keys, path => path.Contains("Skeletons", StringComparison.Ordinal));

        // Każdy wariant ma własne proporcje.
        Assert.False(look.IsSame(_kit.Look));
        _store.Save((_kit with { Look = look }).WithVariant("Wielkogłowy") with { Look = _kit.Look });
        var loaded = Assert.Single(_store.Load(out _));
        Assert.True(loaded.Look.Proportions.IsOriginal);
        Assert.Equal(1.5f, Assert.Single(loaded.Variants).Look.Proportions.Head);
    }

    /// <summary>Pas z klamrą, a na nim sakiewka z guzikiem. Każda z tych czterech rzeczy to osobna bryła z 12 trójkątów.</summary>
    private void AddBelt()
    {
        ImportedPart[] boxes =
        [
            CreateBox("Belt", 0, new(0, 0, 2.5f), new(3, 3, 0.6f), _ => [new(2, 1)]), CreateBox("Belt", 0, new(2, 0, 2.3f), new(0.6f, 0.6f, 0.8f), _ => [new(1, 1)]),
            CreateBox("Belt", 0, new(2.3f, 0, 2.3f), new(0.02f, 0.1f, 0.1f), _ => [new(1, 1)]), CreateBox("Belt", 0, new(0, 1.5f, 2.5f), new(0.3f, 0.02f, 0.3f), _ => [new(2, 1)]),
        ];
        // Każda ściana ma na teksturze własne miejsce.
        ImportedVertex[] vertices = [.. boxes.SelectMany(box => box.Vertices).Select((vertex, i) => vertex with { Texture = (new Vector2(i / 4 % 10, i / 40) + vertex.Texture * 0.9f) / 10 })];
        Save(boxes[0] with { Vertices = vertices, Indices = [.. boxes.Index().SelectMany(box => box.Item.Indices.Select(index => index + box.Index * 24))] });
        AddPart(null, isPulled: false, out _);
    }

    /// <summary>Trójkąty bez błędu zaokrąglenia, który zostaje po przesunięciu tam i z powrotem.</summary>
    private static List<string> RoundTriangles(ModelContent model) => [.. model.Parts.SelectMany(part => part.Mesh.Indices.Chunk(3).Select(triangle =>
        string.Join(' ', triangle.Select(index => part.Mesh.Vertices[index].Position).Select(place => $"{place.X + 100:0.00} {place.Y + 100:0.00} {place.Z + 100:0.00}").Order(StringComparer.Ordinal)))).Order(StringComparer.Ordinal)];

    /// <summary>Miejsca na krawędziach, które mają trójkąt tylko z jednej strony.</summary>
    private static HashSet<Vector3> FindRim(MeshPart mesh)
    {
        var edges = new Dictionary<(Vector3, Vector3), int>();
        foreach (var triangle in mesh.Indices.Chunk(3))
            for (var i = 0; i < 3; i++)
            {
                var (a, b) = (mesh.Vertices[triangle[i]].Position, mesh.Vertices[triangle[(i + 1) % 3]].Position);
                var key = edges.ContainsKey((b, a)) ? (b, a) : (a, b);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        return [.. edges.Where(edge => edge.Value == 1).SelectMany(edge => new[] { edge.Key.Item1, edge.Key.Item2 })];
    }

    // Biblioteka

    [Fact]
    public void Whole_model_from_a_file_is_divided_like_the_unit_and_keeps_its_textures()
    {
        _game.Exchange.Export(_library, _library.GetFile(Captain)!, File);

        var asset = _designer.ReadAsset(File);
        Assert.Equal((LibraryKind.Model, 6, ""), (asset.Facts.Kind, asset.Facts.Bones.Count, asset.Problem));
        Assert.Equal(["Head", "L_Ankle", "L_Leg", "Root", "Spine", "Sword"], asset.Facts.Bones.Select(bone => bone.Name).Order());
        Assert.True(_workshop.IsFitting(asset.Facts.Bones));
        Assert.Equal(["Captain", "Guard"], _designer.FindUnits(_library, asset.Facts.Bones, TestContext.Current.CancellationToken).Names);

        var pieces = TakeFile("Kapitan", asset.Facts.Kind);
        Assert.Equal(["Głowa, Kapitan", "Tułów, Kapitan", "Nogi, Kapitan", "Broń, Kapitan"], pieces.Select(piece => piece.Name));
        Assert.Equal(_kit.Slots.Select(slot => slot.Id), pieces.Select(piece => piece.Slot));
        Assert.All(pieces, piece => Assert.Equal((0, false), (piece.OpenPoints, piece.Notes.Any(note => note.IsProblem))));
        var look = AddPieces(pieces);
        var after = Read(_workshop.Compose(_kit, look).Library, Model);
        Assert.Equal(asset.Facts.Triangles, after.Parts.Sum(part => part.Mesh.Indices.Length) / 3);
        // Kapitan jest dwa razy większy, a jego głowa kończy się na 12, czyli tutaj na 6.
        Assert.Equal(6, GetBox(after.Parts.SelectMany(part => part.Mesh.Vertices).Select(vertex => vertex.Position)).Max.Z, 0.02f);
        Assert.All(after.Parts, part => Assert.NotNull(part.Material.Texture));
    }

    [Fact]
    public void Model_bound_to_the_bones_in_another_pose_comes_out_the_same()
    {
        _game.Exchange.Export(_library, _library.GetFile(Captain)!, File);
        var expected = TakeBoxes();

        // Tak zapisany jest Fanatyk z Renegatów: kości Zbrojnego, ale siatka połączona z nimi w postawie do walki.
        var scene = GltfReader.Read(System.IO.File.ReadAllBytes(File));
        var skin = Assert.Single(scene.Skins);
        Matrix4x4[] places = [.. skin.InverseBind.Select(ExchangeAxes.Invert)];
        var posed = new Dictionary<int, Matrix4x4>();
        Matrix4x4 Pose(int joint)
        {
            if (posed.TryGetValue(joint, out var known))
                return known;
            var parent = Array.IndexOf(skin.Joints, scene.Nodes[skin.Joints[joint]].Parent);
            // Kostki zestaw nie ma, więc nie ma też do czego jej wyprostować. Rusza się tylko razem z nogą.
            var turn = scene.Nodes[skin.Joints[joint]].Name == "L_Ankle" ? Matrix4x4.Identity : Matrix4x4.CreateFromYawPitchRoll(0.3f * (joint + 1), 0.5f, 0.2f * joint);
            return posed[joint] = turn * (parent < 0 ? places[joint] : places[joint] * skin.InverseBind[parent] * Pose(parent));
        }
        // Punkt z kilkoma kośćmi ma wrócić tam, gdzie był, więc średnia liczy się z ruchów w stronę powrotu.
        Matrix4x4[] back = [.. places.Select((place, joint) => ExchangeAxes.Invert(Pose(joint)) * place)];
        Matrix4x4 FindMove(GltfInfluence[] skin) => ExchangeAxes.Invert(skin.Aggregate(new Matrix4x4(), (sum, influence) => sum + back[influence.Joint] * influence.Weight));
        GltfPrimitive Move(GltfPrimitive part) => part with
        {
            Positions = [.. part.Positions.Select((position, i) => Vector3.Transform(position, FindMove(part.Skin[i])))],
            Normals = [.. part.Normals.Select((normal, i) => Vector3.TransformNormal(normal, FindMove(part.Skin[i])))],
        };
        System.IO.File.WriteAllBytes(File, GltfWriter.Write(scene with
        {
            Animations = [],
            Meshes = [.. scene.Meshes.Select(mesh => mesh with { Primitives = [.. mesh.Primitives.Select(Move)] })],
            Skins = [skin with { InverseBind = [.. places.Select((_, joint) => ExchangeAxes.Invert(Pose(joint)))] }],
        }));

        Assert.True(_workshop.IsFitting(_designer.ReadAsset(File).Facts.Bones));
        Assert.Equal(expected, TakeBoxes());

        (string, int, (Vector3, Vector3))[] TakeBoxes() => [.. TakeFile("Kapitan", LibraryKind.Model).Select(piece =>
            (piece.Name, piece.Triangles, Round(GetBox(new SceneConverter(GltfReader.Read(piece.Content), null, new Dictionary<string, string>()).Parts.SelectMany(part => part.Vertices).Select(vertex => vertex.Position)))))];
    }

    [Fact]
    public void Solids_moved_by_one_bone_stay_together()
    {
        _game.Exchange.Export(_library, _library.GetFile(Captain)!, File);
        var before = TakeFile("Kapitan", LibraryKind.Model);
        var scene = GltfReader.Read(System.IO.File.ReadAllBytes(File));
        var spine = Array.FindIndex(scene.Skins[0].Joints, joint => scene.Nodes[joint].Name == "Spine");
        // Naramiennik i jego kolec, który sięga aż obok głowy.
        ImportedPart[] armour = [CreateBox("Naramiennik", 0, new(3, 0, 5), new(2, 2, 2), _ => [new(spine, 1)]), CreateBox("Kolec", 0, new(3, 0, 9), new(0.5f, 0.5f, 1), _ => [new(spine, 1)])];
        System.IO.File.WriteAllBytes(File, GltfWriter.Write(scene with
        {
            Meshes = [.. scene.Meshes.Select(mesh => mesh.Name != "BodyShape" ? mesh : mesh with { Primitives = [armour.Select(part => PartReader.ToPrimitive(part, 0)).Aggregate(Assert.Single(mesh.Primitives), Join)] })],
        }));

        var after = TakeFile("Kapitan", LibraryKind.Model);
        Assert.Equal(before.Select(piece => (piece.Name, piece.Triangles + (piece.Slot == FindSlot("Tułów") ? 24 : 0))), after.Select(piece => (piece.Name, piece.Triangles)));

        static GltfPrimitive Join(GltfPrimitive one, GltfPrimitive other) => one with
        {
            Positions = [.. one.Positions, .. other.Positions],
            Normals = [.. one.Normals, .. other.Normals],
            Texture = [.. one.Texture, .. other.Texture],
            Skin = [.. one.Skin, .. other.Skin],
            Indices = [.. one.Indices, .. other.Indices.Select(index => index + one.Positions.Length)],
        };
    }

    [Fact]
    public void Part_with_the_bones_of_the_unit_goes_to_its_place()
    {
        Save(CreateBox("Miecz", 0, new(3, 0, 2), new(0.5f, 0.5f, 3), _ => [new(4, 1)]));

        Assert.Equal(LibraryKind.Weapon, _designer.ReadAsset(File).Facts.Kind);
        var piece = Assert.Single(TakeFile("Miecz", LibraryKind.Weapon));
        Assert.Equal((FindSlot("Broń"), 12), (piece.Slot, piece.Triangles));
        AddPieces([piece]);
        Assert.Equal((new(2.75f, -0.25f, 0.5f), new(3.25f, 0.25f, 3.5f)), Round(GetBox(Assert.Single(_workshop.ShowPart(_kit, piece.Slot, _kit.Parts[^1].Id).Model.Parts).Mesh.Vertices.Select(vertex => vertex.Position))));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(100, 0, 0)]
    public void Weapon_without_bones_takes_the_place_the_size_and_the_direction_of_the_old_one(float x, float y, float z)
    {
        var kit = _store.Add(_designer.CreateKit(_library, _library.GetFile(Captain)!, "Kapitan"));
        var workshop = _designer.Open(_library, kit, _store.GetFolder(kit));
        // Broń kapitana ma 4 na wysokość, a ta leży, bywa sto razy większa i stoi daleko od środka.
        var (way, scale) = (Vector3.Normalize(new(x, y, z)), new Vector3(x, y, z).Length());
        WriteLoose(CreateBox("Spear", 0, way * scale * 30, (new Vector3(0.3f) + way * 4.7f) * scale, _ => []));

        var asset = _designer.ReadAsset(File);
        Assert.Equal((LibraryKind.Weapon, 0), (asset.Facts.Kind, asset.Facts.Bones.Count));
        var piece = Assert.Single(workshop.TakeFile(kit, File, "Spear", LibraryKind.Weapon, cancellation: TestContext.Current.CancellationToken));
        Assert.Equal(kit.Slots.Single(slot => slot.Name == "Broń").Id, piece.Slot);
        kit = _store.AddPart(kit, piece.Name, piece.Slot, piece.Triangles, piece.Content, out var part);
        var mesh = Assert.Single(workshop.ShowPart(kit, piece.Slot, part.Id).Model.Parts).Mesh;
        var (min, max) = GetBox(mesh.Vertices.Select(vertex => vertex.Position));
        var size = max - min;
        Assert.Equal(scale > 1 ? 4 : 5, size.Z, 0.05f);
        Assert.True(size.X < 0.5f && size.Y < 0.5f, $"Broń ma {size}.");
        Assert.Equal(new(6, 0), Vector2.Round(new Vector2(min.X + max.X, min.Y + max.Y) * 5) / 10);
        Assert.InRange((min.Z + max.Z) / 2, 3, 7);
        Assert.All(mesh.Skin, skin => Assert.Equal("Sword", workshop.Bones[Assert.Single(ModelExporter.ReadInfluences(skin)).Joint]));
    }

    [Fact]
    public void Hat_without_bones_sits_on_the_head_and_keeps_a_sensible_size()
    {
        WriteLoose(CreateBox("Hat", 0, new(40, 0, 0), new(1.2f, 1.2f, 0.4f), _ => []));

        var piece = Assert.Single(TakeFile("Kapelusz", LibraryKind.Headwear));
        Assert.Null(piece.Slot);
        AddPieces([piece]);
        var mesh = Assert.Single(_workshop.ShowPart(_kit, null, _kit.Parts[^1].Id).Model.Parts).Mesh;
        var (min, max) = Round(GetBox(mesh.Vertices.Select(vertex => vertex.Position)));
        Assert.Equal(new(-0.6f, 0.6f, 0.4f), Vector3.Round(new Vector3(min.X, max.X, max.Z - min.Z) * 10) / 10);
        Assert.InRange(max.Z, HeadStart + 1, 5.5f);
        Assert.All(mesh.Skin, skin => Assert.Equal("Head", _workshop.Bones[Assert.Single(ModelExporter.ReadInfluences(skin)).Joint]));
    }

    [Fact]
    public void Unit_with_other_bones_fits_nobody_and_becomes_a_stiff_addition()
    {
        _game.Exchange.Export(_library, _library.GetFile(ExchangeFixture.Model)!, File);
        var facts = _designer.ReadAsset(File).Facts;

        Assert.False(_workshop.IsFitting(facts.Bones));
        Assert.DoesNotContain("Guard", _designer.FindUnits(_library, facts.Bones, TestContext.Current.CancellationToken).Names);
        var piece = Assert.Single(TakeFile("Bohater", LibraryKind.Model));
        Assert.Equal((null, facts.Triangles), (piece.Slot, piece.Triangles));
    }

    [Fact]
    public void Dense_mesh_becomes_several_parts_the_game_accepts()
    {
        var dense = CreateColumn(0, [.. Enumerable.Range(0, 400).Select(ring => (3.5f + ring * 0.005f, 1.2f))], _ => [], sides: 200);
        WriteLoose(dense with { Node = "Helmet", Mesh = "Helmet" });
        Assert.True(dense.Vertices.Length > ushort.MaxValue);

        var asset = _designer.ReadAsset(File);
        Assert.Equal(dense.Indices.Length / 3, asset.Facts.Triangles);
        Assert.All(asset.Model.Parts, part => Assert.InRange(part.Mesh.Vertices.Length, 1, ushort.MaxValue));
        var piece = Assert.Single(TakeFile("Hełm", LibraryKind.Headwear));
        Assert.DoesNotContain(piece.Notes, note => note.IsProblem);
        var look = AddPieces([piece]);
        Assert.Equal(_kit.Cut.Length + dense.Indices.Length / 3, Read(_workshop.Compose(_kit, look).Library, Model).Parts.Sum(part => part.Mesh.Indices.Length) / 3);
    }

    [Fact]
    public void File_shows_the_pose_of_its_nodes_and_ignores_the_pattern()
    {
        // Kość odsunięta po połączeniu z siatką przesuwa ją tak samo jak w każdej przeglądarce plików glTF.
        Save(CreateBox("Miecz", 0, new(3, 0, 2), Vector3.One, _ => [new(4, 1)]), scene => scene with
        {
            Nodes = [.. scene.Nodes.Select(node => node.Name == "Sword" ? node with { Local = node.Local with { Position = node.Local.Position + new Vector3(10, 0, 0) } } : node)],
        });

        var asset = _designer.ReadAsset(File);
        Assert.Equal(12, asset.Facts.Triangles);
        Assert.Equal((new(12.5f, -0.5f, 1.5f), new(13.5f, 0.5f, 2.5f)), Round((asset.Model.Min, asset.Model.Max)));
        Assert.Equal(3, asset.Facts.Bones.Single(bone => bone.Name == "Sword").X, 0.01f);
    }

    [Theory]
    [InlineData(LibraryKind.Weapon)]
    [InlineData(LibraryKind.Headwear)]
    [InlineData(LibraryKind.Model)]
    public void Model_without_a_skeleton_takes_things_from_the_library_too(string kind)
    {
        var kit = _store.Add(_designer.CreateKit(_library, _library.GetFile(Bench)!, "Ławka"));
        WriteLoose(CreateBox("Rzecz", 0, Vector3.Zero, new(1, 1, 3), _ => []));

        var piece = Assert.Single(_designer.Open(_library, kit, _store.GetFolder(kit)).TakeFile(kit, File, "Rzecz", kind, cancellation: TestContext.Current.CancellationToken));
        Assert.Equal((null, 12), (piece.Slot, piece.Triangles));
        Assert.DoesNotContain(piece.Notes, note => note.IsProblem);
    }

    [Fact]
    public void Lighter_version_has_the_same_size_and_leaves_the_file_alone()
    {
        WriteLoose(CreateDome(rings: 60, sides: 80));
        var (file, all) = (System.IO.File.ReadAllBytes(File), Assert.Single(TakeFile("Hełm", LibraryKind.Headwear)));

        var light = Assert.Single(TakeFile("Hełm", LibraryKind.Headwear, 400));
        Assert.Equal(60 * 80 * 2 + 78, all.Triangles);
        Assert.InRange(light.Triangles, 300, 400);
        var (one, other) = (_workshop.ShowPiece(all).Model, _workshop.ShowPiece(light).Model);
        Assert.InRange(Vector3.Distance(one.Min, other.Min) + Vector3.Distance(one.Max, other.Max), 0, 0.05f * Vector3.Distance(one.Min, one.Max));
        Assert.Equal(file, System.IO.File.ReadAllBytes(File));
        Assert.Throws<OperationCanceledException>(() => _workshop.TakeFile(_kit, File, "Hełm", LibraryKind.Headwear, 400, new(canceled: true)));
    }

    [Fact]
    public void Lighter_whole_model_is_divided_into_the_same_places()
    {
        _game.Exchange.Export(_library, _library.GetFile(Captain)!, File);
        var all = TakeFile("Kapitan", LibraryKind.Model);

        var light = TakeFile("Kapitan", LibraryKind.Model, all.Sum(piece => piece.Triangles) * 3 / 4);
        Assert.True(light.Sum(piece => piece.Triangles) < all.Sum(piece => piece.Triangles));
        Assert.Equal(all.Select(piece => piece.Key), light.Select(piece => piece.Key));
        Assert.Equal(_kit.Slots.Select(slot => slot.Id), light.Select(piece => piece.Key));
    }

    [Fact]
    public void Pieces_are_tried_on_without_joining_the_kit()
    {
        _game.Exchange.Export(_library, _library.GetFile(Captain)!, File);
        var pieces = TakeFile("Kapitan", LibraryKind.Model);
        WriteLoose(CreateDome(rings: 4, sides: 6));
        LibraryPiece hat = Assert.Single(TakeFile("Kapelusz", LibraryKind.Headwear)), head = pieces[0], legs = pieces[2];
        var look = AddPieces([legs]);
        var files = Directory.GetFiles(_store.GetFolder(_kit)).Length;

        var view = _workshop.Try(_kit, look, [head, hat]);
        var original = _workshop.Show(_kit, look);
        // Głowa zastępuje tę z gry, kapelusz dochodzi, a nogi założone wcześniej zostają.
        Assert.Equal(original.Triangles - _kit.CountTriangles(head.Slot!) + head.Triangles + hat.Triangles, view.Triangles);
        Assert.Contains(view.Pieces, piece => piece.Part == _kit.Parts[^1].Id);
        // Z dwóch rzeczy na to samo miejsce widać tę późniejszą, a na zajętym miejscu nową.
        Assert.Equal(view.Triangles, _workshop.Try(_kit, look, [head, hat, head]).Triangles);
        Assert.DoesNotContain(_workshop.Try(_kit, look, [legs]).Pieces, piece => piece.Part == _kit.Parts[^1].Id);
        Assert.Equal(original.Triangles, _workshop.Try(_kit, look, []).Triangles);
        Assert.Equal((1, files), (_kit.Parts.Count, Directory.GetFiles(_store.GetFolder(_kit)).Length));
    }

    [Fact]
    public void New_version_of_a_part_keeps_everything_that_was_changed()
    {
        var part = AddFromLibrary(CreateDome(rings: 8, sides: 12));
        var view = _workshop.ShowPart(_kit, null, part.Id);
        var box = GetBox(view.Model.Parts[0].Mesh.Vertices.Select(vertex => vertex.Position));
        var middle = (box.Min.Z + box.Max.Z) / 2;
        int[] upper = [.. Enumerable.Range(0, view.Triangles).Where(triangle => GetHeight(view, triangle) > middle)];
        _kit = _workshop.RemovePiece(_kit, part.Id, upper.ToHashSet());
        var lower = Enumerable.Range(0, view.Triangles).Except(upper).First();
        part = _kit.FindPart(part.Id)! with
        {
            Place = new(X: 1, TurnZ: 30, Size: 2),
            Dyes = [new("#808080", "#701f1a")],
            Finish = new(Gloss: 0.5f),
            Paint = [new("Hełm_Metal", "Farba.tekstura-00000001.png")],
            Decals = [new("herb", "Lew", "Lew.tekstura-00000002.png", lower, 0.3f, 0.3f, 0.2f)],
            Effects = [new("ogien", "Ogień", "Fx/Fire.(Effect).xdb", 1) { Triangle = lower }, new("dym", "Dym", "Fx/Smoke.(Effect).xdb", 1)],
        };
        _kit = _kit.WithPart(part);
        var expected = Round(GetPlain(part.Id));

        var renewed = Renew(part, CreateDome(rings: 16, sides: 24));
        Assert.Empty(renewed.Lost);
        Assert.Equal((part.Dyes, part.Finish, part.Name, part.Id), (renewed.Part.Dyes, renewed.Part.Finish, renewed.Part.Name, renewed.Part.Id));
        Assert.Equal(part.Paint, renewed.Part.Paint);
        Assert.Equal([null], renewed.Part.Effects.Skip(1).Select(effect => effect.Triangle));
        Assert.Equal(16 * 24 * 2 + 22, renewed.Part.Triangles + Enumerable.Range(0, 2000).Count(triangle => KitOrigin.Has(renewed.Part.Removed, triangle)));
        _kit = _kit.WithPart(renewed.Part);
        // Góry nadal nie ma, a dół leży tam, gdzie leżał, choć cała część ma teraz inny środek.
        var actual = GetPlain(part.Id);
        Assert.InRange(Vector3.Distance(expected.Min, actual.Min) + Vector3.Distance(expected.Max, actual.Max), 0, 0.12f * Vector3.Distance(expected.Min, expected.Max));

        // Inny układ tekstury: malowanie trafiłoby w przypadkowe miejsca, więc nie przechodzi, a reszta tak.
        var other = CreateDome(rings: 16, sides: 24);
        var moved = Renew(renewed.Part, other with { Vertices = [.. other.Vertices.Select(vertex => vertex with { Texture = new(vertex.Texture.Y * 0.4f, 1 - vertex.Texture.X * 0.5f) })] });
        Assert.Equal(["malowanie"], moved.Lost);
        Assert.Empty(moved.Part.Paint);
        Assert.Equal((1, renewed.Part.Triangles), (moved.Part.Decals.Count, moved.Part.Triangles));

        (Vector3 Min, Vector3 Max) GetPlain(string id) => GetBox(_workshop.ShowPart(_kit.WithPart(_kit.FindPart(id)! with { Paint = [], Decals = [] }), null, id).Model.Parts.SelectMany(mesh => mesh.Mesh.Vertices).Select(vertex => vertex.Position));
    }

    [Fact]
    public void Changed_color_follows_the_texture_of_the_new_version()
    {
        PartColor[] colors = [new("#4a4648", 0.6f), new("#d99a55", 0.4f)];
        var spot = new TextureSpot(0, 0.5f, 0.5f);
        KitDye[] dyes = [new("#49464a", "#0f7bb5"), new("#d99a55", "#701f1a"), new("#20c040", "#ffffff"), new("#444444", "#000000") { Spot = spot }];

        var moved = PartDyer.Follow(dyes, wanted => wanted is null ? colors : [new("#d99a55", 1)]);

        // Zielonego już nie ma, a we fragmencie nie ma szarego, więc te dwie zmiany zostają takie, jakie były.
        Assert.Equal([dyes[0] with { Source = "#4a4648" }, .. dyes[1..]], moved);
        Assert.Same(moved, PartDyer.Follow(moved, wanted => wanted is null ? colors : []));
    }

    [Fact]
    public void Own_part_goes_to_the_library_with_everything_that_was_changed()
    {
        var part = AddFromLibrary(CreateDome(rings: 8, sides: 12));
        var view = _workshop.ShowPart(_kit, null, part.Id);
        _kit = _workshop.RemovePiece(_kit, part.Id, Enumerable.Range(0, 24).ToHashSet());
        part = _kit.FindPart(part.Id)! with { Dyes = [new("#808080", "#701f1a")], Place = new(X: 1, Size: 2), Shape = _workshop.FindShape(_kit, part.Id, null) with { Width = 1.4f }, Finish = new(Gloss: 0.5f, Mirror: 0.2f) };
        _kit = _kit.WithPart(part);
        var expected = Round(GetBox(_workshop.ShowPart(_kit, null, part.Id).Model.Parts.SelectMany(mesh => mesh.Mesh.Vertices).Select(vertex => vertex.Position)));

        var copy = _workshop.Save(_kit, part.Id);
        Assert.Equal((LibraryKind.Headwear, view.Triangles - 24, 0.5f, 0.2f), (copy.Kind, copy.Triangles, copy.Finish.Gloss, copy.Finish.Mirror));

        // Ten sam plik w tej samej jednostce leży tam, gdzie leżała część, i ma jej kolor bez żadnych ustawień.
        System.IO.File.WriteAllBytes(File, copy.Content);
        var facts = _designer.ReadAsset(File).Facts;
        Assert.Equal((copy.Triangles, 1), (facts.Triangles, facts.Textures.Count));
        Assert.Throws<InvalidDataException>(() => _workshop.Save(_kit, "nie ma"));
        var piece = Assert.Single(TakeFile("Mój hełm", copy.Kind));
        Assert.Equal((null, copy.Triangles), (piece.Slot, piece.Triangles));
        _kit = _kit with { Look = new() };
        AddPieces([piece]);
        var model = _workshop.ShowPart(_kit, null, _kit.Parts[^1].Id).Model;
        AssertRed(model.Parts[0].Material.Texture!.Levels[0]);
        var actual = GetBox(model.Parts.SelectMany(mesh => mesh.Mesh.Vertices).Select(vertex => vertex.Position));
        Assert.InRange(Vector3.Distance(expected.Max - expected.Min, actual.Max - actual.Min), 0, 0.05f);
    }

    [Fact]
    public void Painted_part_of_the_game_becomes_a_part_of_the_library_too()
    {
        _kit = _kit.WithPainted(FindSlot("Głowa"), out var head);
        _kit = _kit.WithPart(head = head with { Dyes = [new(Assert.Single(_workshop.FindColors(_kit, head.Id)).Color, "#701f1a")] });

        var copy = _workshop.Save(_kit, head.Id);
        Assert.Equal((LibraryKind.Head, _kit.CountTriangles(head.Slot!)), (copy.Kind, copy.Triangles));
        System.IO.File.WriteAllBytes(File, copy.Content);
        Assert.Equal(["Root", "Head"], _designer.ReadAsset(File).Facts.Bones.Select(bone => bone.Name).Intersect(["Root", "Head"]));
        var piece = Assert.Single(TakeFile("Głowa", copy.Kind));
        Assert.Equal((head.Slot, copy.Triangles), (piece.Slot, piece.Triangles));
        var before = GetBox(_workshop.ShowPart(_kit, head.Slot, head.Id).Model.Parts.SelectMany(mesh => mesh.Mesh.Vertices).Select(vertex => vertex.Position));
        AddPieces([piece]);
        var model = _workshop.ShowPart(_kit, head.Slot, _kit.Parts[^1].Id).Model;
        Assert.Equal(Round(before), Round(GetBox(model.Parts.SelectMany(mesh => mesh.Mesh.Vertices).Select(vertex => vertex.Position))));
        AssertRed(model.Parts[0].Material.Texture!.Levels[0]);
    }

    private static float GetHeight(KitView view, int triangle) => Enumerable.Range(triangle * 3, 3).Average(corner => view.Model.Parts[0].Mesh.Vertices[view.Model.Parts[0].Mesh.Indices[corner]].Position.Z);

    private KitPart AddFromLibrary(ImportedPart mesh)
    {
        WriteLoose(mesh);
        _kit = _store.AddPart(_kit, Assert.Single(TakeFile("Hełm", LibraryKind.Headwear)), new("element", "1", ""), out var part);
        return part;
    }

    private PartRenewal Renew(KitPart part, ImportedPart mesh)
    {
        WriteLoose(mesh);
        var piece = Assert.Single(TakeFile("Hełm", LibraryKind.Headwear));
        return _workshop.Renew(_kit, part with { File = _store.WriteVersion(_kit, part.Name, piece.Content), Triangles = piece.Triangles });
    }

    private IReadOnlyList<LibraryPiece> TakeFile(string name, string kind, int? limit = null) => _workshop.TakeFile(_kit, File, name, kind, limit, TestContext.Current.CancellationToken);

    /// <summary>Hełm jak pół kuli.</summary>
    private static ImportedPart CreateDome(int rings, int sides) =>
        CreateColumn(0, [.. Enumerable.Range(0, rings + 1).Select(ring => MathF.SinCos(ring * 1.4f / rings)).Select(angle => (angle.Sin, angle.Cos))], _ => [], sides) with { Node = "Helmet", Mesh = "Helmet" };

    /// <summary>Dodaje części do zestawu i zakłada je wszystkie.</summary>
    private KitLook AddPieces(IReadOnlyList<LibraryPiece> pieces)
    {
        foreach (var piece in pieces)
        {
            _kit = _store.AddPart(_kit, piece.Name, piece.Slot, piece.Triangles, piece.Content, out var part, piece.Group);
            _kit = _kit with { Look = part.IsAddition ? _kit.Look.Toggle(part.Id) : _kit.Look.Choose(part.Slot!, part.Id) };
        }
        return _kit.Look;
    }

    /// <summary>Plik z samą siatką, bez kości i bez obrazka, jak z serwisu z modelami.</summary>
    private void WriteLoose(ImportedPart part) => System.IO.File.WriteAllBytes(File, GltfWriter.Write(new([new(part.Node, -1, GltfTransform.Identity, 0)],
        [new(part.Mesh, [PartReader.ToPrimitive(part, 0)])], [new("Metal", new(0.5f, 0.5f, 0.5f, 1), -1)], [], [], [], [])));
}
