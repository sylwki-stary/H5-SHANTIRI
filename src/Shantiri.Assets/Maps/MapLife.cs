using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>To, co rusza się na mapie samo: pogoda, rozbryzgi fal, piana na morzu i ptaki.</summary>
internal sealed class MapLife(ResourceLibrary library, MapLooks looks, Terrain terrain)
{
    private const string WaterEffects = "Effects/_(Effect)/Environment/Water/";

    // Gra losuje chwile z dokładnością do milisekundy. Tu są zaokrąglone, bo efekty, które ruszają razem, liczy się raz.
    private const float DelayStep = 0.25f;

    private const float FoamHeight = 1.5f, FoamPeriod = 3, FoamSpeed = 0.667f;
    private const int CornersPerFoam = 20, FoamStops = 16, MaxBirds = 50, BirdRows = 16;

    // Liczby losowe są za każdym razem takie same, więc mapa też.
    private readonly Random _random = new(terrain.Width * 7919 + terrain.Height);

    public IReadOnlyList<SceneActor> Create(ResourceObject map, IReadOnlyList<Shore> shores) =>
        [.. terrain.IsUnderground ? [] : CreateWeather(map), .. CreateSplashes(shores), .. CreateFoam(), .. CreateBirds(map)];

    // H5-Render: docs/pseudocode/rain.md §3, VA 00589640 i 00A9AD50
    private IEnumerable<SceneActor> CreateWeather(ResourceObject map)
    {
        foreach (var field in map.Items("Weather").Where(SceneReader.IsSet))
            if (SceneReader.TryRead(() => library.ReadObject(field)) is { } weather && looks.ReadEffect(weather.Find("Effect")) is { } effect)
                yield return effect with { Place = Matrix4x4.CreateTranslation(0, 0, weather.Number("Height", 10)) };
    }

    // Rozbryzg zaczyna się wtedy, gdy fala sięga najdalej. H5-Render: docs/pseudocode/crags-shore.md §6, VA 00C16EE0
    private IEnumerable<SceneActor> CreateSplashes(IReadOnlyList<Shore> shores)
    {
        if (shores.Count == 0 || ReadWaterEffect("Surf01") is not { } first || ReadWaterEffect("Surf02") is not { } second)
            yield break;
        foreach (var shore in shores)
            yield return (shore.IsSecondKind ? second : first) with
            {
                Place = Matrix4x4.CreateRotationZ(MathF.Atan2(shore.ToLand.Y, shore.ToLand.X) + MathF.PI) * Matrix4x4.CreateTranslation(new(shore.Center, Surf.Height)),
                Delay = Round((shore.Phase <= 0.5f ? 3 : 9) - 6 * shore.Phase),
            };
    }

    // Założenie: efekt piany zaczyna się w tej samej chwili co jej droga, więc piana zmienia miejsce między swoimi powtórzeniami.
    // Gra losuje każde następne miejsce, a tu jest ich kilkanaście i wracają. H5-Render: docs/pseudocode/crags-shore.md §7, VA 00B6CDB0 i 00B6CC30
    private IEnumerable<SceneActor> CreateFoam()
    {
        var corners = new List<Vector2>();
        var pairs = 0;
        for (var y = 0; y <= terrain.Height; y++)
            for (var x = 0; x <= terrain.Width; x++)
                if (terrain.GetLevel(x, y) == 0)
                {
                    corners.Add(new(2 * x, 2 * y));
                    pairs += y < terrain.Height && terrain.GetLevel(x, y + 1) == 0 ? 1 : 0;
                }
        if (pairs < CornersPerFoam || ReadWaterEffect("Foam") is not { } foam)
            yield break;
        for (var i = 0; i < pairs / CornersPerFoam; i++)
        {
            var delay = Round(_random.NextSingle() * FoamPeriod);
            Vector3[] stops = [.. Enumerable.Range(0, FoamStops).Select(_ => new Vector3(corners[_random.Next(corners.Count)], FoamHeight))];
            yield return foam with { Delay = delay, Route = new(stops, new(0, -FoamSpeed, 0), FoamPeriod, -delay) };
        }
    }

    // Założenie: Speed to jednostki na sekundę, a Height to wysokość nad poziomem zero.
    // H5-Render: docs/pseudocode/part-classes.md §6, VA 00A9AF90; docs/engine/14a-terrain-functions.md §13, VA 00A9AC40
    private IEnumerable<SceneActor> CreateBirds(ResourceObject map)
    {
        var count = Math.Min(MaxBirds, terrain.Width * terrain.Height * (int)map.Number("BirdsAmount") / 100 / 10);
        if (count <= 0 || map.Find("Birds") is not { } field || !SceneReader.IsSet(field) || SceneReader.TryRead(() => library.ReadObject(field)) is not { } birds
            || looks.ReadBirds(birds) is not var (model, motions) || motions.Count == 0)
            yield break;
        var (width, height, speed) = (2 * terrain.Width, 2 * terrain.Height, birds.Number("Speed", 20));
        if (speed <= 0)
            yield break;
        for (var i = 0; i < count; i++)
        {
            Vector3[] rows = [.. Enumerable.Range(0, BirdRows).Select(_ => new Vector3(0, _random.NextSingle() * (height - 1), birds.Number("Height", 10)))];
            yield return new(model, motions[_random.Next(motions.Count)]) { Route = new(rows, new(speed, 0, 0), width / speed, _random.NextSingle() * (width - 1) / speed) };
        }
    }

    // Pola bez pliku w grze nie robią nic, więc brak efektu nie jest błędem mapy.
    private SceneActor? ReadWaterEffect(string name) => library.GetFile($"{WaterEffects}{name}.xdb") is { } file
        ? looks.ReadEffect(new("Effect", file.Path, []) { Link = new(file.Path, file, null, IsMissing: false) }) : null;

    private static float Round(float seconds) => MathF.Round(seconds / DelayStep) * DelayStep;
}
