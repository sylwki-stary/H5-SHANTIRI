using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta dźwięki, które wskazuje scena albo mapa.</summary>
internal sealed class SceneSoundReader(ResourceLibrary library)
{
    // Wiele obiektów mapy ma ten sam dźwięk, a jego próbki zajmują dużo pamięci.
    private readonly Dictionary<string, GameSound?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _problems = [];

    public SceneSounds Read(SceneContent scene)
    {
        var links = scene.Sounds;
        BackgroundSounds?[] backgrounds = [.. links.Backgrounds.Select(ReadBackground)];
        PlacedSound[] objects =
        [
            .. from item in links.Objects
               let sound = ReadSound(item.Sound)
               where sound is not null
               select new PlacedSound(item.IsAlwaysPlaced ? sound with { IsPlaced = true } : sound, item.Place),
            // H5-Render: docs/pseudocode/sound.md §11, VA 00B1A260
            .. from actor in scene.Actors
               where actor.Animation is { Sound: not null }
               let animation = actor.Animation
               select new PlacedSound(animation.Sound!, actor.Place.Translation)
               {
                   Route = actor.Route,
                   Delay = actor.Delay,
                   Period = animation.SpeedFactor > 0 ? animation.Clip.Duration / animation.SpeedFactor : 0,
               },
        ];
        return new(backgrounds, [.. links.Tracks.Select(ReadTrack)], objects, [.. _problems]) { BackgroundGrid = links.BackgroundGrid, TrackGrid = links.TrackGrid };
    }

    private BackgroundSounds? ReadBackground(ResourceField field)
    {
        if (SceneReader.TryRead(() => library.ReadObject(field)) is not { } set)
        {
            _problems.Add($"Nie odczytano dźwięków tła: {SceneReader.FileOf(field)}.");
            return null;
        }
        var background = new BackgroundSounds(set.Find("Loop") is { } loop && SceneReader.IsSet(loop) ? ReadSound(loop) : null,
            [.. set.Items("sounds").Where(SceneReader.IsSet).Select(ReadSound).OfType<GameSound>()], Math.Max(0, set.Number("MinPauseTime")), Math.Max(0, set.Number("MaxPauseTime")));
        return background is { Loop: null, Singles.Count: 0 } ? null : background;
    }

    private GameSound? ReadSound(ResourceField field)
    {
        if (field.Link is not { } link)
            return Read();
        var key = $"{link.Path}#{link.ObjectId}";
        if (!_sounds.TryGetValue(key, out var sound))
            _sounds.Add(key, sound = Read());
        return sound;

        GameSound? Read()
        {
            var problems = new List<string>();
            var found = new AnimationReader(library).ReadSound(field, problems);
            _problems.UnionWith(problems);
            return found;
        }
    }

    // Czasy w pliku są w milisekundach. H5-Render: docs/pseudocode/sound.md §7, VA 00D03DA0
    private SceneTrack ReadTrack(ResourceField field)
    {
        var source = SceneReader.TryRead(() => library.ReadObject(field));
        return new(() => source is not null && new SoundReader(library).Read(field.Link?.File!, source) is { } sound ? sound
            : throw new InvalidDataException($"Gra nie ma tego utworu: {SceneReader.FileOf(field)}."))
        {
            FadeIn = Find("FadeIn"),
            FadeOut = Find("FadeOut"),
            MinPause = Find("MinPausedTime"),
            MaxPause = Find("MaxPausedTime"),
        };

        float Find(string name) => Math.Max(0, source?.Number(name) ?? 0) / 1000;
    }
}
