using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta pliki dźwięku oraz obiekty Sound i Music, które je wskazują.</summary>
internal sealed class SoundReader(ResourceLibrary library)
{
    /// <summary>Rozpoznaje format po początku pliku, bo pliki w katalogach BIN nie mają rozszerzeń.</summary>
    public static SoundContent Read(byte[] file) => file switch
    {
        [(byte)'R', (byte)'I', (byte)'F', (byte)'F', ..] => WaveReader.Read(file),
        [(byte)'O', (byte)'g', (byte)'g', (byte)'S', ..] => VorbisReader.Read(file),
        [(byte)'I', (byte)'D', (byte)'3', ..] or [0xFF, >= 0xE0, ..] => throw new InvalidDataException("Program nie odtwarza jeszcze plików MP3."),
        _ => throw new InvalidDataException("To nie jest plik dźwięku WAV ani OGG."),
    };

    public static bool IsSoundFile(ResourceFile file) => file.Extension is ".wav" or ".ogg" or ".mp3"
        || file.Path.StartsWith("bin/Sounds/", StringComparison.OrdinalIgnoreCase) || file.Path.StartsWith("bin/SoundsLoc/", StringComparison.OrdinalIgnoreCase);

    public GameSound? Read(ResourceFile file, ResourceObject? source) => source?.Type switch
    {
        null => IsSoundFile(file) ? new(file.Path, library.Read(file, Read)) : null,
        "Sound" => ReadSound(source),
        "Music" => ReadMusic(source),
        _ => null,
    };

    // H5-Render: docs/pseudocode/sound.md §1 (SSound) i §6: głośność to VolumeBase · 255.
    // Gra losuje jeszcze głośność (VolumeVar) i wysokość (FrequencyVar). Losowanie robi FMOD, a badania nie podają wzoru, więc dźwięk gra tu bez niego.
    private GameSound ReadSound(ResourceObject source)
    {
        if (source.ContentFile is not { } file)
            throw new InvalidDataException("Gra nie ma pliku tego dźwięku.");
        var sound = new GameSound(file.Path, library.Read(file, Read), source.Flag("Loop"), Math.Clamp(source.Number("VolumeBase", 1), 0, 1))
        {
            IsPlaced = source.Flag("Is3D"), MinDistance = source.Number("MinDistance"), MaxDistance = source.Number("MaxDistance"),
        };
        // H5-Render: docs/pseudocode/sound-code.md §2, VA 00B26780: gra podaje FMOD te pola zamienione miejscami.
        // Założenie: granic, które nie wyznaczają odcinka w dźwięku, FMOD nie przyjmuje i powtarza całość.
        var (start, end) = (source.Number("EndingSamples"), source.Number("StartSamples"));
        return start >= 0 && start < end && end <= sound.Content.Length ? sound with { LoopStart = (int)start, LoopEnd = (int)end } : sound;
    }

    // Muzyka leży w folderze gry poza archiwami, a ścieżka jest zapisana względem katalogu data, na przykład ..\Music\a2\utwór.ogg.
    private GameSound ReadMusic(ResourceObject source)
    {
        var name = source.Text("FileName").Replace('\\', '/');
        if (name.Length == 0)
            throw new InvalidDataException("Ten utwór nie ma podanego pliku.");
        if (library.DataFolder is not { } data || Path.GetDirectoryName(data) is not { } game)
            throw new InvalidDataException("Nie odczytano utworu, bo nie wiadomo, gdzie jest katalog data.");
        var path = Path.GetFullPath(Path.Combine(data, name));
        // Obiekt może pochodzić z cudzego moda, więc nie może wskazać dowolnego pliku na dysku.
        if (!path.StartsWith(Path.TrimEndingDirectorySeparator(game) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Utwór wskazuje plik poza folderem gry: {name}");
        if (!File.Exists(path))
            throw new InvalidDataException($"Gra nie ma pliku tego utworu: {path}");
        return new(path, ResourceLibrary.Parse(File.ReadAllBytes(path), Read));
    }
}
