using System.Numerics;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

public sealed class ModelTests : IDisposable
{
    private readonly GameFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Parts_take_materials_in_order_and_the_last_one_repeats()
    {
        AddGeometry("<NumMeshes>2</NumMeshes><MaterialQuantities><Item>2</Item><Item>1</Item></MaterialQuantities>", 2, 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/><Item href=\"b.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", "<Material><Priority>1</Priority></Material>");
        AddText("b.xdb", "<Material><Priority>2</Priority></Material>");

        var model = Read("model.xdb");

        Assert.Equal([1, 2, 2], model.Parts.Select(part => part.Material.Priority));
        Assert.Equal((new Vector3(0, 0, 0), new Vector3(1, 1, 0)), (model.Min, model.Max));
        Assert.Empty(model.Problems);
    }

    [Fact]
    public void Model_is_found_through_other_objects()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("");
        AddText("unit.xdb", "<Character><Model href=\"/model.xdb#xpointer(/Model)\"/></Character>");
        AddText("loop.xdb", "<Character><Model href=\"/loop.xdb#xpointer(/Character)\"/></Character>");

        Assert.Equal("model.xdb", Read("unit.xdb").Name);
        // Bez materiału gra rysuje część na szaro.
        Assert.Equal(new Vector3(0.8f), Read("geometry.xdb").Parts[0].Material.Color);
        var library = _game.Load();
        Assert.Null(library.ReadModel(library.GetFile("loop.xdb")!, library.ReadObject(library.GetFile("loop.xdb")!)));
    }

    [Fact]
    public void Material_fields_and_textures_are_read()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("""
            <Item href="#n:inline(Material)" id="m"><Material>
              <Texture href="/t.xdb#xpointer(/Texture)"/><Gloss href="/t.xdb#xpointer(/Texture)"/><SpecFactor>12.5</SpecFactor>
              <AlphaMode>AM_ALPHA_TEST</AlphaMode><LightingMode>L_SELFILLUM</LightingMode><Is2Sided>true</Is2Sided><AddPlaced>true</AddPlaced>
              <TranslucentColor><x>0.5</x><y>0</y><z>1</z></TranslucentColor>
            </Material></Item>
            """);
        AddText("t.xdb", "<Texture><DestName href=\"t.dds\"/><AddrType>WRAP_X</AddrType></Texture>");
        _game.AddLoose("t.dds", Dds(2, 2, 1, 32, 0xFF00, new byte[16]));

        var material = Read("model.xdb").Parts[0].Material;

        Assert.Equal((true, false), (material.Texture!.WrapX, material.Texture.WrapY));
        Assert.Same(material.Texture, material.Gloss);
        Assert.Null(material.Bump);
        Assert.Equal((12.5f, 5f, MaterialAlpha.Test), (material.SpecFactor, material.DetailScale, material.Alpha));
        Assert.Equal((true, true, true, new Vector3(0.5f, 0, 1)), (material.IsSelfLit, material.IsTwoSided, material.IsAdditive, material.Translucency));
    }

    [Fact]
    public void Everything_the_preview_cannot_show_is_reported()
    {
        AddGeometry("<NumMeshes>1</NumMeshes><MeshWindAffected><Item>true</Item></MeshWindAffected>", 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", """
            <Material><Texture href="/brak.xdb#xpointer(/Texture)"/><MetalMirror>0.5</MetalMirror><FloatParam>1</FloatParam><Effect>M_WATER</Effect></Material>
            """);

        var problems = Read("model.xdb").Problems;

        Assert.Equal(4, problems.Count);
        Assert.Contains("Nie odczytano tekstury: a.xdb, pole Texture.", problems);
        Assert.Contains(problems, problem => problem.Contains("M_WATER"));
    }

    [Fact]
    public void Texture_motion_depends_on_the_material_kind_and_wind()
    {
        AddGeometry("<NumMeshes>3</NumMeshes><MeshWindAffected><Item>false</Item><Item>true</Item></MeshWindAffected>", 1, 1, 1);
        AddModel("<Item href=\"spin.xdb#xpointer(/Material)\"/><Item href=\"spin.xdb#xpointer(/Material)\"/><Item href=\"clouds.xdb#xpointer(/Material)\"/>");
        AddText("spin.xdb", "<Material><FloatParam>2</FloatParam></Material>");
        AddText("clouds.xdb", "<Material><FloatParam>1.024</FloatParam><AlphaMode>AM_OPAQUE</AlphaMode><Effect>M_CLOUDS_H5</Effect></Material>");

        var model = Read("model.xdb");

        Assert.Equal([(2f, 0f, MaterialAlpha.Opaque), (0, 0, MaterialAlpha.Opaque), (0, 1, MaterialAlpha.Overlay)],
            model.Parts.Select(part => (part.Material.Spin, part.Material.Scroll, part.Material.Alpha)));
        Assert.True(model.HasMovingTextures);
        Assert.Equal(["Kołysanie na wietrze nie jest jeszcze pokazane"], model.Problems.Select(problem => problem.TrimEnd('.')));
    }

    [Fact]
    public void Model_finds_the_effect_that_moves_it()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("");
        AddText("Shield.(Effect).xdb", """
            <Effect><Models><Item href="#n:inline(ModelInstance)" id="a"><ModelInstance>
              <Model href="/model.xdb#xpointer(/Model)"/><SkelAnim href="/wave.xdb#xpointer(/BasicSkelAnim)"/>
            </ModelInstance></Item></Models></Effect>
            """);
        AddText("wave.xdb", "<BasicSkelAnim/>");

        var library = _game.Load().WithLinks(TestContext.Current.CancellationToken);
        var file = library.GetFile("model.xdb")!;
        var animation = Assert.Single(library.FindAnimations(file, library.ReadObject(file)));

        Assert.Equal(("wave", "Część efektu Shield", "Shield.(Effect).xdb"), (animation.Name, animation.Source, animation.Effect?.Path));
    }

    [Fact]
    public void Model_without_a_usable_mesh_is_an_error()
    {
        AddText("model.xdb", "<Model><Geometry href=\"/brak.xdb#xpointer(/Geometry)\"/></Model>");
        Assert.Throws<InvalidDataException>(() => Read("model.xdb"));
        AddText("geometry.xdb", "<Geometry><uid>00000000-0000-0000-0000-000000000001</uid><NumMeshes>1</NumMeshes></Geometry>");
        Assert.Throws<InvalidDataException>(() => Read("geometry.xdb"));
    }

    [Fact]
    public void Light_is_read_only_from_a_light_file()
    {
        AddText("light.xdb", "<AmbientLight><LightColor><x>0.1</x><y>0.2</y><z>0.3</z></LightColor><Pitch>35</Pitch><Yaw>-40</Yaw></AmbientLight>");
        AddText("other.xdb", "<Material/>");
        var library = _game.Load();

        var light = library.ReadLight(library.GetFile("light.xdb")!);

        Assert.Equal((new Vector3(0.1f, 0.2f, 0.3f), Vector3.Zero, 35f, -40f), (light.Light, light.Shade, light.Pitch, light.Yaw));
        Assert.Throws<InvalidDataException>(() => library.ReadLight(library.GetFile("other.xdb")!));
    }

    [Fact]
    public void Black_particle_and_lamp_colors_become_neutral()
    {
        AddText("plain.xdb", "<AmbientLight><LightColor><x>1</x><y>1</y><z>1</z></LightColor><Whitening>false</Whitening></AmbientLight>");
        AddText("smoke.xdb", "<AmbientLight><ParticlesColor><x>0.1</x><y>0</y><z>0</z></ParticlesColor></AmbientLight>");
        var library = _game.Load();

        var plain = library.ReadLight(library.GetFile("plain.xdb")!);

        Assert.Equal((Vector3.One, new Vector3(0.25f), Vector3.One), (plain.Light, plain.Particles, plain.PointLights));
        Assert.Equal(new Vector3(0.1f, 0, 0), library.ReadLight(library.GetFile("smoke.xdb")!).Particles);
    }

    [Fact]
    public void Missing_skeleton_is_reported_and_rigid_meshes_lose_their_bones()
    {
        AddGeometry("<NumMeshes>1</NumMeshes><MeshNames><Item>Flag</Item></MeshNames><MeshAnimated><Item>false</Item></MeshAnimated>", 1);
        AddText("model.xdb", """
            <Model><Skeleton href="/brak.xdb#xpointer(/Skeleton)"/><Geometry href="/geometry.xdb#xpointer(/Geometry)"/></Model>
            """);

        var model = Read("model.xdb");

        Assert.Null(model.Skeleton);
        Assert.Equal(["Nie odczytano szkieletu, więc model się nie porusza."], model.Problems);
        Assert.Equal("Flag", model.Parts[0].MeshName);
        Assert.Empty(model.Parts[0].Mesh.Skin);
    }

    [Fact]
    public void Animations_come_from_sets_models_and_skeletons()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddText("skeleton.xdb", "<Skeleton><Animations><Item href=\"wave.xdb#xpointer(/BasicSkelAnim)\"/></Animations></Skeleton>");
        AddText("model.xdb", """
            <Model><Skeleton href="/skeleton.xdb#xpointer(/Skeleton)"/><Geometry href="/geometry.xdb#xpointer(/Geometry)"/></Model>
            """);
        AddText("set.xdb", """
            <AnimSet><animations>
              <Item><Kind>idle00</Kind><Anim href="idle.xdb#xpointer(/BasicSkelAnim)"/></Item>
              <Item><Kind>death</Kind><Anim/></Item>
            </animations></AnimSet>
            """);
        AddText("unit.xdb", """
            <Character><Model href="/model.xdb#xpointer(/Model)"/><ArenaAnimSet href="/set.xdb#xpointer(/AnimSet)"/><AdvMapAnimSet/></Character>
            """);

        Assert.Equal([("idle00", "Arena"), ("wave", "Szkielet")], Find("unit.xdb"));
        Assert.Equal([("wave", "Szkielet")], Find("model.xdb"));
    }

    [Fact]
    public void Model_and_animation_find_the_character_that_uses_them()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("");
        AddText("idle.xdb", "<BasicSkelAnim/>");
        AddText("other.xdb", "<BasicSkelAnim/>");
        AddText("set.xdb", """
            <AnimSet><animations><Item><Kind>idle00</Kind><Anim href="idle.xdb#xpointer(/BasicSkelAnim)"/></Item></animations></AnimSet>
            """);
        AddText("unit.xdb", """
            <Character><Model href="/model.xdb#xpointer(/Model)"/><AdvMapAnimSet href="/set.xdb#xpointer(/AnimSet)"/></Character>
            """);

        Assert.Empty(Find("model.xdb"));
        var library = _game.Load().WithLinks(TestContext.Current.CancellationToken);
        Assert.Equal([("idle00", "Mapa przygody, unit.xdb")], Find("model.xdb", library));
        Assert.Equal([("idle", "Animacja")], Find("idle.xdb", library));
        Assert.Equal(["model.xdb", "model.xdb", null], new[] { "idle.xdb", "set.xdb", "other.xdb" }
            .Select(path => library.ReadModel(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!))?.Name));
    }

    [Fact]
    public void Animation_without_a_clip_is_an_error()
    {
        AddText("idle.xdb", "<BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid></BasicSkelAnim>");
        var library = _game.Load();
        var animation = Assert.Single(library.FindAnimations(library.GetFile("idle.xdb")!, library.ReadObject(library.GetFile("idle.xdb")!)));

        Assert.Throws<InvalidDataException>(() => library.ReadAnimation(animation));
    }

    private (string, string)[] Find(string path, IResourceLibrary? library = null)
    {
        library ??= _game.Load();
        return [.. library.FindAnimations(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!))
            .Select(animation => (animation.Name, animation.Source))];
    }

    private ModelContent Read(string path)
    {
        var library = _game.Load();
        return library.ReadModel(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!))!;
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);

    private void AddModel(string materials) =>
        AddText("model.xdb", $"<Model><Materials>{materials}</Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");

    /// <summary>Siatki o podanych liczbach części. Każda część to jeden trójkąt.</summary>
    private void AddGeometry(string fields, params int[] parts) => AddGeometry(_game, fields, parts);

    /// <summary>Plik geometry.xdb z jednym trójkątem.</summary>
    internal static void AddTriangle(GameFixture game) => AddGeometry(game, "<NumMeshes>1</NumMeshes>", 1);

    private static void AddGeometry(GameFixture game, string fields, params int[] parts)
    {
        game.AddLoose("geometry.xdb", $"<Geometry><uid>00000000-0000-0000-0000-000000000001</uid>{fields}</Geometry>", GameFixture.New);
        var part = Block(1, [
            .. Vector(2, 3, Floats(0, 0, 0, 1, 0, 0, 0, 1, 0)), .. Vector(3, 3, new byte[60]),
            .. Vector(5, 3, [0, 0, 1, 0, 2, 0]), .. Vector(7, 1, [0, 0, 1, 0, 2, 0])]);
        var meshes = parts.SelectMany(count => Block(1, [.. Enumerable.Repeat(part, count).SelectMany(bytes => bytes)]));
        game.AddLoose("bin/Geometries/00000000-0000-0000-0000-000000000001", Envelope(Block(2, [.. meshes])));
    }
}
