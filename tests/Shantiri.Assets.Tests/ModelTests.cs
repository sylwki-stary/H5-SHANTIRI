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
    public void Parts_take_materials_in_order_and_the_rest_is_dark_red()
    {
        AddGeometry("<NumMeshes>2</NumMeshes><MaterialQuantities><Item>2</Item><Item>1</Item></MaterialQuantities>", 2, 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/><Item href=\"b.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", "<Material><Priority>1</Priority></Material>");
        AddText("b.xdb", "<Material><Priority>2</Priority></Material>");

        var model = Read("model.xdb");

        Assert.Equal([1, 2, 0], model.Parts.Select(part => part.Material.Priority));
        Assert.Equal(new Vector3(0.8f, 0, 0), model.Parts[2].Material.Color);
        Assert.Equal((new Vector3(0, 0, 0), new Vector3(1, 1, 0)), (model.Min, model.Max));
        Assert.Equal(["Model ma mniej materiałów niż części, więc ostatnie części są ciemnoczerwone, tak jak w grze."], model.Problems);
    }

    [Fact]
    public void Without_a_list_of_quantities_the_last_material_repeats_and_nothing_sways()
    {
        AddGeometry("<NumMeshes>3</NumMeshes><MeshWindAffected><Item>true</Item><Item>true</Item><Item>true</Item></MeshWindAffected>", 1, 1, 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/><Item href=\"b.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", "<Material><Priority>1</Priority></Material>");
        AddText("b.xdb", "<Material><Priority>2</Priority></Material>");

        var model = Read("model.xdb");

        Assert.Equal([(1, null), (2, null), (2, null)], model.Parts.Select(part => (part.Material.Priority, part.Material.WindSpeed)));
        Assert.Empty(model.Problems);
    }

    [Fact]
    public void Special_material_ignores_fields_of_a_generic_one()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/>");
        const string texture = "href=\"/brak.xdb#xpointer(/Texture)\"";
        AddText("a.xdb", $"<Material><Effect>M_CLOUDS_H5</Effect><Is2Sided>true</Is2Sided><LightingMode>L_SELFILLUM</LightingMode><DynamicMode>DM_FORCE_DYNAMIC</DynamicMode>"
            + $"<Gloss {texture}/><Mirror {texture}/><DetailTexture {texture}/><Bump {texture}/><SpecFactor>9</SpecFactor><CastShadow>false</CastShadow><AddPlaced>true</AddPlaced></Material>");
        AddText("sky.xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material><Effect>M_VIRTUAL_SKY</Effect><FloatParam>-2</FloatParam></Material></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");

        var (clouds, sky) = (Read("model.xdb"), Read("sky.xdb").Parts[0].Material);

        Assert.Empty(clouds.Problems);
        var material = clouds.Parts[0].Material;
        Assert.Equal((false, false, false, false, 0, true), (material.IsTwoSided, material.IsSelfLit, material.IsDynamic, material.CastsShadow, material.SpecFactor, material.IsAdditive));
        Assert.Equal((true, 1), (sky.IsVirtualSky, sky.Zoom)); // ujemne powiększenie gra zamienia na 1
    }

    [Fact]
    public void Model_is_found_through_other_objects()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("");
        AddText("unit.xdb", "<Character><Model href=\"/model.xdb#xpointer(/Model)\"/></Character>");
        AddText("loop.xdb", "<Character><Model href=\"/loop.xdb#xpointer(/Character)\"/></Character>");

        Assert.Equal("model.xdb", Read("unit.xdb").Name);
        // Sama siatka, bez modelu, jest w programie szara.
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
        AddGeometry("<NumMeshes>1</NumMeshes>", 2);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", """
            <Material><Texture href="/brak.xdb#xpointer(/Texture)"/><DielMirror>0</DielMirror><Effect>M_REFLECT_WATER</Effect></Material>
            """);

        var problems = Read("model.xdb").Problems;

        Assert.Equal(2, problems.Count);
        Assert.Contains("Nie odczytano tekstury: a.xdb, pole Texture.", problems);
        Assert.Contains(problems, problem => problem.StartsWith("DielMirror wynosi 0", StringComparison.Ordinal) && problem.EndsWith(": a.xdb.", StringComparison.Ordinal));
    }

    [Fact]
    public void Gaps_in_the_game_are_not_reported_as_unread()
    {
        AddGeometry("<NumMeshes>2</NumMeshes>", 1, 1);
        AddText("model.xdb", """
            <Model><Materials><Item/><Item href="/a.xdb#xpointer(/Material)"/></Materials><Skeleton href="/skel.xdb#xpointer(/Skeleton)"/>
            <Geometry href="/geometry.xdb#xpointer(/Geometry)"/></Model>
            """);
        AddText("a.xdb", "<Material><Texture href=\"/old.xdb#xpointer(/Texture)\"/></Material>");
        AddText("old.xdb", "<Texture><DestName href=\"\"/></Texture>");
        AddText("skel.xdb", "<Skeleton><uid>00000000-0000-0000-0000-000000000009</uid></Skeleton>");

        Assert.Equal(
        [
            "Gra nie ma obrazu tekstury: a.xdb, pole Texture.",
            "Gra nie ma pliku ze szkieletem, więc animowany model nie ma w niej ruchomych części. Tutaj stoją nieruchomo.",
            "Model nie ma listy MaterialQuantities, więc części bez materiału gra nie rysuje. Tutaj są szare.",
            "Model nie podaje materiału: materiał 1.",
        ], Read("model.xdb").Problems.Order(StringComparer.Ordinal));
        var parts = Read("model.xdb").Parts;
        Assert.Equal(new Vector3(0.8f), parts[0].Material.Color);
        Assert.Equal((null, true), (parts[1].Material.Texture, parts[1].Material.IsTextureMissing));
        AddText("model.xdb", "<Model><Geometry/></Model>");
        Assert.StartsWith("Ten model jest pusty", Assert.Throws<InvalidDataException>(() => Read("model.xdb")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_place_on_the_list_is_dark_red_and_a_broken_texture_is_not_a_missing_one()
    {
        AddGeometry("<NumMeshes>1</NumMeshes><MaterialQuantities><Item>4</Item></MaterialQuantities>", 4);
        AddModel("<Item/><Item href=\"a.xdb#xpointer(/Material)\"/><Item href=\"b.xdb#xpointer(/Material)\"/><Item href=\"c.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", "<Material><Texture href=\"/none.xdb#xpointer(/Texture)\"/></Material>");
        AddText("b.xdb", "<Material><Texture href=\"/t.xdb#xpointer(/Texture)\"/></Material>");
        AddText("c.xdb", "<Material><Texture/></Material>");
        AddText("t.xdb", "<Texture><DestName href=\"t.dds\"/></Texture>");
        _game.AddLoose("t.dds", [1, 2, 3]);

        var materials = Read("model.xdb").Parts.Select(part => part.Material).ToArray();

        Assert.Equal(new Vector3(0.8f, 0, 0), materials[0].Color);
        Assert.Equal([false, true, false, false], materials.Select(material => material.IsTextureMissing));
    }

    [Fact]
    public void Texture_motion_depends_on_the_material_kind_and_wind()
    {
        AddGeometry("<NumMeshes>3</NumMeshes><MaterialQuantities><Item>1</Item><Item>1</Item><Item>1</Item></MaterialQuantities><MeshWindAffected><Item>false</Item><Item>true</Item></MeshWindAffected>", 1, 1, 1);
        AddModel("<Item href=\"spin.xdb#xpointer(/Material)\"/><Item href=\"spin.xdb#xpointer(/Material)\"/><Item href=\"clouds.xdb#xpointer(/Material)\"/>");
        AddText("spin.xdb", "<Material><FloatParam>2</FloatParam></Material>");
        AddText("clouds.xdb", "<Material><FloatParam>1.024</FloatParam><AlphaMode>AM_OPAQUE</AlphaMode><Effect>M_CLOUDS_H5</Effect></Material>");

        var model = Read("model.xdb");

        Assert.Equal([(2f, 0f, MaterialAlpha.Opaque), (0, 0, MaterialAlpha.Opaque), (0, 1, MaterialAlpha.Overlay)],
            model.Parts.Select(part => (part.Material.Spin, part.Material.Scroll, part.Material.Alpha)));
        Assert.True(model.HasMovingMaterials);
        Assert.Equal([null, 3, null], model.Parts.Select(part => part.Material.WindSpeed));
        Assert.Empty(model.Problems);
    }

    [Theory]
    [InlineData("M_REFLECT_WATER", MaterialKind.ReflectingWater, true)]
    [InlineData("M_ANIM_WATER", MaterialKind.AnimatedWater, true)]
    [InlineData("M_WATER", MaterialKind.Water, true)]
    [InlineData("M_SURF", MaterialKind.Surf, true)]
    [InlineData("M_TERRAIN", MaterialKind.Terrain, true)]
    [InlineData("M_SIMPLE_SKY", MaterialKind.Sky, false)]
    [InlineData("M_VIRTUAL_SKY", MaterialKind.Sky, false)]
    [InlineData("M_TRACKS", MaterialKind.Tracks, false)]
    public void Material_kinds_lie_on_the_scene_without_shadows(string effect, MaterialKind kind, bool usesVertexAlpha)
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", $"<Material><Effect>{effect}</Effect><FloatParam>3</FloatParam><DielMirror>0.5</DielMirror></Material>");

        var material = Read("model.xdb").Parts[0].Material;

        Assert.Equal((kind, MaterialAlpha.Overlay, usesVertexAlpha, kind == MaterialKind.Terrain, false), (material.Kind, material.Alpha, material.UsesVertexAlpha, material.CastsShadow, material.IsMirror));
        Assert.Equal((kind == MaterialKind.Sky ? 3 : 1, kind == MaterialKind.ReflectingWater ? 3 : 0, 0), (material.Zoom, material.WaterLevel, material.Spin));
    }

    [Fact]
    public void Mirror_and_shadow_fields_are_read()
    {
        AddGeometry("<NumMeshes>1</NumMeshes>", 1);
        AddModel("<Item href=\"a.xdb#xpointer(/Material)\"/>");
        AddText("a.xdb", """
            <Material><Mirror href="/t.xdb#xpointer(/Texture)"/><MetalMirror>0.25</MetalMirror><DielMirror>0.5</DielMirror>
              <CastShadow>false</CastShadow><DynamicMode>DM_FORCE_DYNAMIC</DynamicMode></Material>
            """);
        AddTexture("t", 2);

        var material = Read("model.xdb").Parts[0].Material;

        Assert.Equal((true, 0.25f, 0.5f), (material.IsMirror, material.MetalMirror, material.DielMirror));
        Assert.Equal((false, true), (material.CastsShadow, material.IsDynamic));
        Assert.NotNull(material.Mirror);
    }

    [Fact]
    public void Light_has_its_shadow_direction_and_surroundings()
    {
        foreach (var name in new[] { "px", "py", "pz", "nx", "ny" })
            AddTexture(name, 2);
        AddTexture("nz", 2);
        AddTexture("big", 4);
        AddLight("a.xdb", "nz", "<ShadowPitch>20</ShadowPitch><ShadowYaw>30</ShadowYaw><MaxShadowHeight>50</MaxShadowHeight>");
        AddLight("b.xdb", "big", "<ShadowPitch>100</ShadowPitch>");
        AddText("c.xdb", "<AmbientLight/>");
        var library = _game.Load();

        var (full, broken, empty) = (Light("a.xdb"), Light("b.xdb"), Light("c.xdb"));

        Assert.Equal(((20, 30), 50, 6, ""), (full.ShadowDirection, full.MaxShadowHeight, full.Environment.Count, full.Problem));
        Assert.Equal((null, 20, 0), (broken.ShadowDirection, broken.MaxShadowHeight, broken.Environment.Count));
        Assert.NotEmpty(broken.Problem);
        Assert.Equal((0, ""), (empty.Environment.Count, empty.Problem));

        SceneLight Light(string path) => library.ReadLight(library.GetFile(path)!);

        void AddLight(string path, string last, string fields)
        {
            var faces = string.Concat(new[] { ("PositiveX", "px"), ("PositiveY", "py"), ("PositiveZ", "pz"), ("NegativeX", "nx"), ("NegativeY", "ny"), ("NegativeZ", last) }
                .Select(face => $"<{face.Item1} href=\"/{face.Item2}.xdb#xpointer(/Texture)\"/>"));
            AddText(path, $"<AmbientLight>{fields}<Sky href=\"#n:inline(CubeTexture)\" id=\"s\"><CubeTexture>{faces}</CubeTexture></Sky></AmbientLight>");
        }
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
    public void Light_brings_sun_flares_clouds_and_rain()
    {
        AddTexture("a", 3);
        const string texture = "href=\"/a.xdb#xpointer(/Texture)\"";
        AddText("flares.xdb", $"""
            <SunFlares><Flares>
              <Item><Texture {texture}/><Distance>-0.5</Distance><Scale>2</Scale><Fade>true</Fade></Item>
              <Item><Texture href="/brak.xdb#xpointer(/Texture)"/><Distance>1</Distance></Item>
            </Flares><OverBright {texture}/></SunFlares>
            """);
        const string pictures = $"<Textures><Item {texture}/><Item/></Textures>";
        AddText("rain.xdb", $"<ParticleInstance><Particle href=\"/p.xdb#xpointer(/Particle)\"/>{pictures}</ParticleInstance>");
        AddText("empty.xdb", $"<ParticleInstance>{pictures}</ParticleInstance>");
        AddText("day.xdb", $"""
            <AmbientLight><SunFlarePitch>40</SunFlarePitch><SunFlareYaw>70</SunFlareYaw><SunFlares href="/flares.xdb#xpointer(/SunFlares)"/>
            <CloudTex {texture}/><Rain href="/rain.xdb#xpointer(/ParticleInstance)"/></AmbientLight>
            """);
        AddText("dry.xdb", "<AmbientLight><Rain href=\"/empty.xdb#xpointer(/ParticleInstance)\"/></AmbientLight>");
        var library = _game.Load();

        var (day, dry) = (library.ReadLight(library.GetFile("day.xdb")!), library.ReadLight(library.GetFile("dry.xdb")!));

        Assert.Equal((40, 70), (day.SunFlares!.Pitch, day.SunFlares.Yaw));
        var flare = Assert.Single(day.SunFlares.Flares);
        Assert.Equal((-0.5f, 2f, true), (flare.Distance, flare.Scale, flare.Fades));
        Assert.NotNull(day.SunFlares.OverBright);
        Assert.NotNull(day.Clouds);
        Assert.Equal([true, false], day.Rain.Select(picture => picture is not null));
        Assert.False(day.Rain[0]!.TakesLightColor);
        Assert.Equal((null, null, 0), (dry.SunFlares, dry.Clouds, dry.Rain.Count)); // bez pliku cząsteczek nie pada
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
        AddGeometry("<NumMeshes>1</NumMeshes><MaterialQuantities><Item>1</Item></MaterialQuantities><MeshNames><Item>Flag</Item></MeshNames><MeshAnimated><Item>false</Item></MeshAnimated>", 1);
        AddText("model.xdb", """
            <Model><Skeleton href="/brak.xdb#xpointer(/Skeleton)"/><Geometry href="/geometry.xdb#xpointer(/Geometry)"/></Model>
            """);

        var model = Read("model.xdb");

        Assert.Null(model.Skeleton);
        Assert.Equal(["Nie odczytano szkieletu. Jeśli brakuje go też w grze, animowany model nie ma tam ruchomych części. Tutaj stoją nieruchomo."], model.Problems);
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
    public void Trail_material_fades_with_its_vertices()
    {
        var clip = new GrannyFile().Int(0x4C, 1).Link(0x50, 0x100).Link(0x100, 0x110).Text(0x110, 0x180, "attack").Float(0x114, 1).Float(0x118, 0.04f);
        _game.AddLoose("bin/Animations/00000000-0000-0000-0000-000000000002", clip.ToArray());
        AddText("trail.xdb", "<Material><AlphaMode>AM_TRANSPARENT</AlphaMode><Priority>7</Priority></Material>");
        const string start = "<BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid>", material = "<SpeedLineMaterial href=\"/trail.xdb#xpointer(/Material)\"/>";
        AddText("a.xdb", $"{start}{material}</BasicSkelAnim>");
        AddText("b.xdb", $"{start}{material}<SpeedLineFallTime>0</SpeedLineFallTime></BasicSkelAnim>");
        AddText("c.xdb", $"{start}<SpeedLineMaterial/></BasicSkelAnim>");
        AddText("d.xdb", $"{start}<SpeedLineMaterial href=\"/brak.xdb#xpointer(/Material)\"/></BasicSkelAnim>");
        var library = _game.Load();

        var trail = Open("a.xdb").Trail!;

        Assert.Equal((0.25f, 7, true, false), (trail.FadeSeconds, trail.Material.Priority, trail.Material.UsesVertexAlpha, trail.Material.CastsShadow));
        Assert.Null(Open("b.xdb").Trail);
        Assert.Null(Open("c.xdb").Trail);
        Assert.Contains("brak.xdb", Assert.Single(Open("d.xdb").Problems));

        AnimationContent Open(string path) =>
            library.ReadAnimation(Assert.Single(library.FindAnimations(library.GetFile(path)!, library.ReadObject(library.GetFile(path)!))));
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

    private void AddTexture(string name, int side)
    {
        AddText($"{name}.xdb", $"<Texture><DestName href=\"{name}.dds\"/></Texture>");
        _game.AddLoose($"{name}.dds", Dds(side, side, 1, 32, 0xFF00, new byte[side * side * 4]));
    }

    private void AddModel(string materials) =>
        AddText("model.xdb", $"<Model><Materials>{materials}</Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");

    /// <summary>Siatki o podanych liczbach części. Każda część to jeden trójkąt.</summary>
    private void AddGeometry(string fields, params int[] parts) => AddGeometry(_game, fields, parts);

    /// <summary>Plik geometry.xdb z jednym trójkątem.</summary>
    /// <param name="parts">Ile części z osobnym materiałem ma siatka.</param>
    internal static void AddTriangle(GameFixture game, int parts = 1) => AddGeometry(game, $"<NumMeshes>1</NumMeshes><MaterialQuantities><Item>{parts}</Item></MaterialQuantities>", parts);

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
