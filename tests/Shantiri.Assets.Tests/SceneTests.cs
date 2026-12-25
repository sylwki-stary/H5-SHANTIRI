using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

public sealed class SceneTests : IDisposable
{
    private const string Model = "<Model href=\"/model.xdb#xpointer(/Model)\"/>";

    private readonly GameFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Scene_gathers_models_buildings_lights_and_fog()
    {
        AddModel();
        AddText("wall.xdb", $"<ArenaEnvObject>{Model}<AnimSet/></ArenaEnvObject>");
        AddText("town.xdb", $"""
            <ArenaModObject><Name>b</Name><DefUpgLevel>1</DefUpgLevel><DefRuinLevel>0</DefRuinLevel><upgrades>
              <Item><ruins><Item><Model href="/brak.xdb#xpointer(/Model)"/></Item></ruins></Item>
              <Item><ruins><Item>{Model}<effects/></Item></ruins></Item>
            </upgrades></ArenaModObject>
            """);
        AddText("fog.xdb", "<DistanceFog><Color><x>0.1</x><y>0.2</y><z>0.3</z></Color><MinDist>20</MinDist><MaxDist>200</MaxDist><MinZDis>1</MinZDis><MaxZDis>-9</MaxZDis><ColorTexture href=\"/panorama.xdb#xpointer(/Texture)\"/></DistanceFog>");
        AddText("panorama.xdb", "<Texture><DestName href=\"panorama.dds\"/><Format>TF_8888</Format></Texture>");
        _game.AddLoose("panorama.dds", ContentTests.Dds(2, 1, 1, 32, 0xFF00, [1, 2, 3, 4, 5, 6, 7, 8]));
        AddText("light.xdb", "<AmbientLight><DistanceFog href=\"/fog.xdb#xpointer(/DistanceFog)\"/><SkyDome href=\"/model.xdb#xpointer(/Model)\"/></AmbientLight>");
        AddScene("""
            <objects><Item href="/wall.xdb#xpointer(/ArenaEnvObject)"/><Item href="/town.xdb#xpointer(/ArenaModObject)"/><Item href="/brak.xdb#xpointer(/ArenaEnvObject)"/></objects>
            <lights>
              <Item><Enabled>true</Enabled><Position><x>1</x><y>2</y><z>3</z></Position><Color><x>1</x><y>0.5</y><z>0</z></Color><Intensity>0.5</Intensity><Radius>7</Radius></Item>
              <Item><Enabled>false</Enabled><Radius>7</Radius></Item>
            </lights>
            <initialCamPos><Pos><x>1</x><y>2</y><z>3</z></Pos><Rot><x>0</x><y>90</y><z>0</z></Rot><Rod>10</Rod><FOV>90</FOV></initialCamPos>
            <AmbientLights><Item href="/light.xdb#xpointer(/AmbientLight)"/></AmbientLights>
            """);

        var model = Read();

        Assert.Equal(["Nie odczytano obiektu sceny: brak.xdb."], model.Problems);
        Assert.Empty(model.Parts);
        var scene = model.Scene!;
        Assert.Equal(2, scene.Actors.Count);
        Assert.All(scene.Actors, actor => Assert.Null(actor.Animation));
        Assert.Equal([1, 2], scene.Actors.Select(actor => actor.Source!.Number));
        Assert.Equal(["wall.xdb", "town.xdb"], scene.Actors.Select(actor => _game.Load().ReadSceneObject(actor.Source!).File!.Path));
        Assert.Equal(new PointLight(new(1, 2, 3), 7, new(0.5f, 0.25f, 0)) { IsStill = true }, Assert.Single(scene.Lights));
        // Kamera stoi w miejscu Pos i patrzy o 90 stopni w lewo od osi Y. Kąt 90 stopni w poziomie to 73,74 w pionie przy obrazie 4:3.
        Assert.InRange(Vector3.Distance(new(-9, 2, 3), scene.Camera.Target), 0, 0.001f);
        Assert.Equal((10, 90, 0, 73.74f), (scene.Camera.Distance, scene.Camera.Yaw, scene.Camera.Pitch, MathF.Round(scene.Camera.FieldOfView, 2)));
        Assert.Equal(new SceneFog(new(0.1f, 0.2f, 0.3f), 20, 200, 1, -9), scene.Light!.Fog! with { Panorama = null });
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], scene.Light.Fog!.Panorama!.Pixels);
        Assert.All(scene.Light.SkyDome!.Parts, part => Assert.False(part.Material.CastsShadow));
    }

    [Fact]
    public void Lightmap_goes_to_the_parts_that_point_at_it()
    {
        AddModel();
        AddText("wall.xdb", $"<ArenaEnvObject>{Model}</ArenaEnvObject>");
        _game.AddLoose("bin/Lightmaps/00000000-0000-0000-0000-000000000009", CreateLightmaps(4));
        AddScene("<uid>00000000-0000-0000-0000-000000000009</uid><objects><Item href=\"/wall.xdb#xpointer(/ArenaEnvObject)\"/></objects>");

        var part = Assert.Single(Read().Scene!.Actors).Model.Parts[0];

        Assert.Equal([1, 2, 3, 4], part.Lightmap!.Levels[0].Pixels);
        Assert.Throws<InvalidDataException>(() => SceneReader.ReadLightmaps(CreateLightmaps(3)));
    }

    [Fact]
    public void Arena_without_a_camera_uses_the_one_of_the_battle()
    {
        AddScene("<objects/>");

        var model = Read();

        Assert.Equal((42, 0, -45), (model.Scene!.Camera.Distance, model.Scene.Camera.Yaw, model.Scene.Camera.Pitch));
        Assert.Null(model.Scene.Light);
    }

    [Fact]
    public void Effects_stand_where_their_place_points()
    {
        // Macierz wierszami, a przesunięcie w czwartej kolumnie.
        var place = Convert.ToHexString(Floats(1, 0, 0, 5, 0, 1, 0, 6, 0, 0, 1, 7, 0, 0, 0, 1));
        AddText("place.xdb", $"<ArenaLocObject><Name>fire</Name><placement>{place}</placement></ArenaLocObject>");
        AddText("light.xdb", "<AnimLight><uid>00000000-0000-0000-0000-000000000004</uid></AnimLight>");
        _game.AddLoose("bin/Lights/00000000-0000-0000-0000-000000000004", EffectTests.CreateLight());
        AddText("effect.xdb", """
            <Effect><Lights><Item href="#n:inline(LightInstance)" id="c"><LightInstance><Light href="light.xdb#xpointer(/AnimLight)"/></LightInstance></Item></Lights></Effect>
            """);
        const string effect = "<Effect href=\"/effect.xdb#xpointer(/Effect)\"/>";
        AddScene($"<objects><Item href=\"/place.xdb#xpointer(/ArenaLocObject)\"/></objects><effects><Item>{effect}<Locator>fire</Locator></Item><Item>{effect}<Locator/></Item></effects>");
        var library = _game.Load();
        var file = library.GetFile("scene.xdb")!;

        var animation = library.ReadAnimation(Assert.Single(library.FindAnimations(file, library.ReadObject(file))));

        Assert.Equal([new(5, 6, 7), Vector3.Zero], animation.Effect!.Lights.Select(light => light.Place.Origin.Translation));
        Assert.Null(animation.Flight);
        Assert.Equal(Matrix4x4.Identity, SceneReader.ReadPlace("00"));
    }

    private ModelContent Read()
    {
        var library = _game.Load();
        var file = library.GetFile("scene.xdb")!;
        return library.ReadModel(file, library.ReadObject(file))!;
    }

    private void AddScene(string fields) => AddText("scene.xdb", $"<ArenaDesc>{fields}</ArenaDesc>");

    private void AddModel()
    {
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material/></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);

    /// <summary>Jeden obraz światła 1 na 1.</summary>
    private static byte[] CreateLightmaps(int length)
    {
        byte[] pixels = [1, 2, 3, 4];
        return Envelope(Block(3, Block(1, [.. Block(1, BitConverter.GetBytes(1)), .. Block(2, BitConverter.GetBytes(1)), .. Block(3, pixels[..length])])));
    }
}
