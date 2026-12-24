using System.Numerics;

namespace Shantiri.Core;

/// <summary>Dźwięki, które wskazuje scena. Czyta je dopiero <see cref="IResourceLibrary.ReadSceneSounds"/>, bo to trwa, a scenę widać i bez nich.</summary>
/// <param name="Backgrounds">Obiekty AmbientSoundSet.</param>
/// <param name="Tracks">Obiekty Music.</param>
/// <param name="Objects">Dźwięki, które słychać z jednego miejsca.</param>
public sealed record SceneSoundLinks(IReadOnlyList<ResourceField> Backgrounds, IReadOnlyList<ResourceField> Tracks, IReadOnlyList<PlacedSoundLink> Objects)
{
    /// <summary>Na którym polu mapy gra które tło. Null, gdy scena ma jedno.</summary>
    public SoundGrid? BackgroundGrid { get; init; }

    /// <summary>Na którym polu mapy gra który utwór. Null, gdy scena ma jeden.</summary>
    public SoundGrid? TrackGrid { get; init; }
}

/// <param name="IsAlwaysPlaced">Dźwięk cichnie z odległością także wtedy, gdy jego obiekt o tym nie mówi.</param>
public sealed record PlacedSoundLink(ResourceField Sound, Vector3 Place, bool IsAlwaysPlaced);

/// <summary>Odczytane dźwięki sceny.</summary>
/// <param name="Backgrounds">Null zamiast tła, którego nie da się odczytać.</param>
/// <param name="Problems">Czego nie słychać i dlaczego.</param>
public sealed record SceneSounds(IReadOnlyList<BackgroundSounds?> Backgrounds, IReadOnlyList<SceneTrack> Tracks, IReadOnlyList<PlacedSound> Objects,
    IReadOnlyList<string> Problems)
{
    public SoundGrid? BackgroundGrid { get; init; }
    public SoundGrid? TrackGrid { get; init; }

    /// <summary>Czy słychać coś poza muzyką.</summary>
    public bool HasSounds => Objects.Count > 0 || Backgrounds.Any(background => background is not null);
}

/// <summary>Tło: jeden dźwięk w pętli i pojedyncze, które gra losuje z przerwami.</summary>
/// <param name="MinPause">Najkrótsza przerwa w sekundach.</param>
/// <param name="MaxPause">Najdłuższa przerwa w sekundach.</param>
// H5-Render: docs/pseudocode/sound.md §10 (SAmbientSoundSet)
public sealed record BackgroundSounds(GameSound? Loop, IReadOnlyList<GameSound> Singles, float MinPause, float MaxPause);

/// <summary>Utwór w tle. Ma dziesiątki megabajtów, więc czyta go dopiero ten, kto go gra.</summary>
/// <param name="Read">Czyta plik, więc wołaj poza wątkiem okna. Zgłasza te same wyjątki co <see cref="IResourceLibrary.ReadSound"/>.</param>
// H5-Render: docs/pseudocode/sound.md §7 (SMusic)
public sealed record SceneTrack(Func<GameSound> Read)
{
    /// <summary>Po ilu sekundach od początku utwór ma pełną głośność.</summary>
    public float FadeIn { get; init; }

    /// <summary>Ile sekund przed końcem utwór zaczyna cichnąć.</summary>
    public float FadeOut { get; init; }

    /// <summary>Przerwa przed następnym utworem w sekundach.</summary>
    public float MinPause { get; init; }
    public float MaxPause { get; init; }
}

/// <summary>Dźwięk, który słychać z jednego miejsca sceny.</summary>
public sealed record PlacedSound(GameSound Sound, Vector3 Place)
{
    /// <summary>Droga, po której porusza się to miejsce, albo null.</summary>
    public SceneRoute? Route { get; init; }

    /// <summary>Po ilu sekundach od początku sceny zaczyna się dźwięk.</summary>
    public float Delay { get; init; }

    /// <summary>Co ile sekund dźwięk bez pętli zaczyna się od nowa, bo powtarza się jego animacja. Zero, gdy gra raz.</summary>
    public float Period { get; init; }
}

/// <summary>Podział mapy na pola z numerami dźwięków.</summary>
/// <param name="Tiles">Wiersz po wierszu: zero to brak dźwięku, a jeden pierwszy dźwięk z listy.</param>
public sealed record SoundGrid(int Width, int Height, byte[] Tiles)
{
    // Pole ma 2 na 2 jednostki.
    private const int TileSize = 2;

    /// <summary>Numer dźwięku w tym miejscu, od zera, albo -1. Punkt spoza mapy dostaje pole z jej brzegu.</summary>
    public int Find(Vector3 place) => Get((int)MathF.Floor(place.X / TileSize), (int)MathF.Floor(place.Y / TileSize));

    /// <summary>Numer dźwięku, który ma najwięcej pól wokół tego miejsca, albo -1. Dzięki temu dźwięk nie skacze na granicy terenów.</summary>
    /// <param name="current">Numer, który wygrywa remis.</param>
    // H5-Render: docs/pseudocode/sound-code.md §9, VA 00815400 (pola 3 na 3); §11: przy remisie gra wybiera przypadkowo, a lepiej, żeby grało dalej to samo
    public int FindMost(Vector3 place, int current)
    {
        var (x, y) = (Math.Clamp((int)MathF.Floor(place.X / TileSize), 0, Width - 1), Math.Clamp((int)MathF.Floor(place.Y / TileSize), 0, Height - 1));
        return Enumerable.Range(0, 9).Select(at => Get(x + at % 3 - 1, y + at / 3 - 1))
            .GroupBy(number => number).OrderByDescending(group => group.Count()).ThenByDescending(group => group.Key == current).First().Key;
    }

    private int Get(int x, int y) => Tiles[Math.Clamp(y, 0, Height - 1) * Width + Math.Clamp(x, 0, Width - 1)] - 1;
}
