using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <param name="Tile">Obiekt AdvMapTile.</param>
/// <param name="Kind">Zero to grunt, jeden droga, a od <see cref="Water"/> woda.</param>
internal sealed record GroundTile(TerrainLayer Layer, ResourceObject Tile, int Kind)
{
    public const int Water = 3;
}

/// <summary>Znajduje dźwięki mapy: tło i muzykę każdego pola oraz dźwięki obiektów.</summary>
internal static class MapSounds
{
    private const int MinWaterWeight = 33;

    // Założenie: muzykę wybiera teren, na który patrzy kamera. W grze liczy się pole pod bohaterem, a obok niego także
    // utwór samego bohatera i kampanii, których podgląd nie zna. H5-Render: docs/pseudocode/sound-code.md §9, VA 00816570
    public static SceneSoundLinks Find(Terrain terrain, IReadOnlyList<GroundTile> tiles, IReadOnlyList<PlacedSoundLink> objects)
    {
        var winners = FindTiles(terrain, tiles);
        var (backgrounds, backgroundGrid) = CreateGrid("AmbientSoundSet");
        var (tracks, trackGrid) = CreateGrid("AdventureMusic");
        return new(backgrounds, tracks, objects) { BackgroundGrid = backgroundGrid, TrackGrid = trackGrid };

        (List<ResourceField>, SoundGrid) CreateGrid(string name)
        {
            var found = new List<ResourceField>();
            var numbers = new byte[tiles.Count];
            for (var i = 0; i < tiles.Count; i++)
            {
                // Kilka kafelków wskazuje zwykle to samo tło.
                if (tiles[i].Tile.Find(name) is not { } field || !SceneReader.IsSet(field))
                    continue;
                var at = field.Link is { } link ? found.FindIndex(item => item.Link is { } other && (other.Path, other.ObjectId) == (link.Path, link.ObjectId)) : -1;
                if (at < 0)
                {
                    at = found.Count;
                    found.Add(field);
                }
                numbers[i] = (byte)(at + 1);
            }
            return (found, new(terrain.Width, terrain.Height, Array.ConvertAll(winners, tile => tile < 0 ? (byte)0 : numbers[tile])));
        }
    }

    /// <summary>Numer kafelka na każdym polu albo -1. Liczy się pierwszy róg pola: woda, gdy ją dobrze widać, a inaczej najsilniejszy z pozostałych.</summary>
    // H5-Render: docs/pseudocode/adventure-panels-code.md (GroundAt), VA 00C0EE90; docs/pseudocode/terrain.md §2 (najniższy grunt kryje wszystko). Założenie: przy równej sile wygrywa kafelek, który leży wyżej.
    private static int[] FindTiles(Terrain terrain, IReadOnlyList<GroundTile> tiles)
    {
        var winners = new int[terrain.Width * terrain.Height];
        var lowest = Enumerable.Range(0, tiles.Count).FirstOrDefault(i => tiles[i].Kind < GroundTile.Water, -1);
        for (var y = 0; y < terrain.Height; y++)
            for (var x = 0; x < terrain.Width; x++)
            {
                var corner = y * (terrain.Width + 1) + x;
                var water = FindStrongest(corner, isWater: true, MinWaterWeight);
                winners[y * terrain.Width + x] = water >= 0 ? water : FindStrongest(corner, isWater: false, 1);
            }
        return winners;

        int FindStrongest(int corner, bool isWater, int least)
        {
            var best = -1;
            for (var i = 0; i < tiles.Count; i++)
            {
                var weight = i == lowest ? byte.MaxValue : tiles[i].Layer.Mask[corner];
                if (tiles[i].Kind >= GroundTile.Water == isWater && weight >= least)
                    (best, least) = (i, weight);
            }
            return best;
        }
    }

    /// <summary>Dźwięk, który obiekt wydaje cały czas. Null, gdy swój dźwięk ma którakolwiek jego animacja, bo wtedy gra tylko ona.</summary>
    /// <param name="shared">Wspólny opis obiektu.</param>
    // H5-Render: docs/pseudocode/sound-code.md §9, VA 00818450 i 00818400
    public static ResourceField? Find(ResourceLibrary library, ResourceObject shared)
    {
        if (shared.Find("AdventureSoundEffect") is not { } sound || !SceneReader.IsSet(sound))
            return null;
        var animations = shared.Find("AnimSet") is { } set && SceneReader.IsSet(set) ? SceneReader.TryRead(() => library.ReadObject(set))?.Items("animations") ?? [] : [];
        return animations.Any(item => SceneReader.TryRead(() => library.ReadObject(SceneReader.Part(item, "Anim")))?.Find("Sound") is { } own && SceneReader.IsSet(own)) ? null : sound;
    }
}
