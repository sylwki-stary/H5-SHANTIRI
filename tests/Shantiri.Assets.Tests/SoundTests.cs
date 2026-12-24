using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Core;
using Xunit;

namespace Shantiri.Assets.Tests;

public sealed class SoundTests : IDisposable
{
    private const string Uid = "00000000-0000-0000-0000-000000000001";

    private readonly GameFixture _game = new();

    public SoundTests() => _game.AddArchive("data/data.pak", ("start.txt", "x", GameFixture.Old));

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Plain_wave_is_read_past_unknown_chunks()
    {
        var sound = SoundReader.Read(CreateWave(1, 2, 48000, 4, 16, [], Bytes(100, -100, 200, -200), extra: [.. "bext"u8, 3, 0, 0, 0, 1, 2, 3, 0]));

        Assert.Equal((2, 48000, 2, "WAV, 16 bitów"), (sound.Channels, sound.Rate, sound.Length, sound.Format));
        Assert.Equal([100, -100, 200, -200], sound.Samples);
        Assert.Equal([0, 256, -32768], SoundReader.Read(CreateWave(1, 1, 8000, 1, 8, [], [128, 129, 0])).Samples);
        Assert.Equal([0x0201], SoundReader.Read(CreateWave(1, 1, 8000, 3, 24, [], [9, 1, 2])).Samples);
    }

    [Fact]
    public void Ima_blocks_are_decoded_and_cut_to_the_real_length()
    {
        // Kolejne różnice: krok 7 i kod 7 dają 11, a krok 16 i kod 15 dają -30.
        byte[] block = [0, 0, 0, 0, 0xF7, 0, 0, 0];

        Assert.Equal([0, 11, -19], SoundReader.Read(CreateWave(0x11, 1, 44100, 8, 4, [2, 0, 9, 0], block, length: 3)).Samples);
        Assert.Equal(9, SoundReader.Read(CreateWave(0x11, 1, 44100, 8, 4, [2, 0, 9, 0], block)).Length);
    }

    [Fact]
    public void Stereo_ima_keeps_the_channels_apart()
    {
        byte[] block = [0, 0, 0, 0, 100, 0, 0, 0, 7, 0, 0, 0, 15, 0, 0, 0];

        Assert.Equal([0, 100, 11, 89], SoundReader.Read(CreateWave(0x11, 2, 44100, 16, 4, [2, 0, 9, 0], block, length: 2)).Samples);
    }

    [Fact]
    public void Microsoft_blocks_use_the_coefficients_from_the_file()
    {
        byte[] extra = [8, 0, 4, 0, 1, 0, .. Bytes(256, 0)];
        byte[] block = [0, .. Bytes(16, 100, 50), 0x1F];

        Assert.Equal([50, 100, 116, 100], SoundReader.Read(CreateWave(2, 1, 44100, 8, 4, extra, block)).Samples);
    }

    [Fact]
    public void Vorbis_gives_the_wave_described_by_its_spectrum()
    {
        const int half = VorbisFile.BlockSize / 2, bin = 5, height = 200;
        var sound = SoundReader.Read(VorbisFile.Create(bin, height, packets: 3));

        Assert.Equal((1, 22050, "OGG Vorbis"), (sound.Channels, sound.Rate, sound.Format));
        Assert.Equal(2 * half, sound.Length);
        for (var i = 0; i < half; i++)
        {
            // Koniec jednego bloku nakłada się na początek drugiego.
            var expected = 32768 * Math.Pow(10, (height - 255) * 7 / 256.0) * (Window(i + half) * Wave(i + half) + Window(i) * Wave(i));
            Assert.Equal(expected, sound.Samples[i], 1.5);
            Assert.Equal(expected, sound.Samples[i + half], 1.5);
        }

        static double Wave(int i) => Math.Cos(Math.PI / half * (i + 0.5 + half / 2.0) * (bin + 0.5));
        static double Window(int i) => Math.Sin(Math.PI / 2 * Math.Pow(Math.Sin((i + 0.5) / (2 * half) * Math.PI), 2));
    }

    [Fact]
    public void Vorbis_is_cut_to_the_length_from_its_last_page()
    {
        Assert.Equal(40, SoundReader.Read(VorbisFile.Create(3, 200, packets: 3, length: 40)).Length);
    }

    [Fact]
    public void Truncated_vorbis_still_gives_its_beginning()
    {
        var file = VorbisFile.Create(5, 200, packets: 5);

        Assert.InRange(SoundReader.Read(file[..^10]).Length, 1, 4 * VorbisFile.BlockSize / 2 - 1);
        Assert.Throws<InvalidDataException>(() => SoundReader.Read(file[..60]));
    }

    [Fact]
    public void Other_formats_are_refused_by_name()
    {
        Assert.Contains("MP3", Assert.Throws<InvalidDataException>(() => SoundReader.Read([(byte)'I', (byte)'D', (byte)'3', 3])).Message);
        Assert.Contains("kodekiem 85", Assert.Throws<InvalidDataException>(() => SoundReader.Read(CreateWave(85, 1, 44100, 1, 0, [], [0]))).Message);
        Assert.Throws<InvalidDataException>(() => SoundReader.Read([1, 2, 3]));
    }

    [Fact]
    public void Sound_object_brings_its_settings_and_the_localized_file()
    {
        AddText("a.(Sound).xdb", $"<Sound><uid>{Uid}</uid><Loop>true</Loop><VolumeBase>0.4</VolumeBase><EndingSamples>1</EndingSamples><StartSamples>3</StartSamples></Sound>");
        AddText("b.(Sound).xdb", $"<Sound><uid>{Uid}</uid><NeedLocalization>true</NeedLocalization></Sound>");
        _game.AddLoose($"bin/Sounds/{Uid}", CreateWave(1, 1, 8000, 2, 16, [], Bytes(1, 2, 3, 4)));
        _game.AddLoose($"bin/SoundsLoc/{Uid}", CreateWave(1, 1, 8000, 2, 16, [], Bytes(9)));

        var first = ReadSound("a.(Sound).xdb")!;
        // Gra zamienia oba pola miejscami.
        Assert.Equal((true, 0.4f, 1, 3), (first.IsLooped, first.Volume, first.LoopStart, first.LoopEnd));
        Assert.Equal([1, 2, 3, 4], first.Content.Samples);

        var second = ReadSound("b.(Sound).xdb")!;
        Assert.Equal((false, 1f, 0, 0), (second.IsLooped, second.Volume, second.LoopStart, second.LoopEnd));
        Assert.Equal([9], second.Content.Samples);
        Assert.Equal([9], ReadSound($"bin/SoundsLoc/{Uid}")!.Content.Samples);
        Assert.Null(ReadSound("start.txt"));
        Assert.Equal(ResourceKind.Sound, _game.Load().GetFile($"bin/Sounds/{Uid}")!.Kind);
    }

    [Fact]
    public void Music_is_read_from_the_game_folder_and_never_from_outside()
    {
        AddText("a.(Music).xdb", @"<Music><FileName>..\Music\a2\song.ogg</FileName></Music>");
        AddText("b.(Music).xdb", @"<Music><FileName>..\Music\none.ogg</FileName></Music>");
        AddText("c.(Music).xdb", @"<Music><FileName>..\..\song.ogg</FileName></Music>");
        Directory.CreateDirectory(Path.Combine(_game.Path, "Music", "a2"));
        File.WriteAllBytes(Path.Combine(_game.Path, "Music", "a2", "song.ogg"), VorbisFile.Create(5, 200, packets: 3));

        Assert.Equal(VorbisFile.BlockSize, ReadSound("a.(Music).xdb")!.Content.Length);
        Assert.StartsWith("Gra nie ma", Assert.Throws<InvalidDataException>(() => ReadSound("b.(Music).xdb")).Message);
        Assert.Contains("poza folderem", Assert.Throws<InvalidDataException>(() => ReadSound("c.(Music).xdb")).Message);
    }

    [Fact]
    public void Missing_or_broken_sound_does_not_stop_the_animation()
    {
        AddText("silent.(Sound).xdb", $"<Sound><uid>{Uid}</uid></Sound>");
        AddText("broken.(Sound).xdb", "<Sound><uid>00000000-0000-0000-0000-000000000002</uid></Sound>");
        _game.AddLoose("bin/Sounds/00000000-0000-0000-0000-000000000002", [1, 2, 3]);
        var library = (Files.ResourceLibrary)_game.Load();

        Assert.Equal(["Gra nie ma dźwięku tej animacji: silent.(Sound).xdb"], Read("silent"));
        Assert.Equal(["Nie odczytano dźwięku broken.(Sound).xdb. To nie jest plik dźwięku WAV ani OGG."], Read("broken"));
        Assert.Equal(["Gra nie ma dźwięku tej animacji: none.(Sound).xdb"], Read("none"));

        List<string> Read(string name)
        {
            var path = $"{name}.(Sound).xdb";
            var problems = new List<string>();
            var file = library.GetFile(path);
            Assert.Null(new AnimationReader(library).ReadSound(new("Sound", path, []) { Link = new(path, file, null, file is null) }, problems));
            return problems;
        }
    }

    private GameSound? ReadSound(string path)
    {
        var library = _game.Load();
        var file = library.GetFile(path)!;
        return library.ReadSound(file, file.Extension == ".xdb" ? library.ReadObject(file) : null);
    }

    private void AddText(string path, string content) => _game.AddLoose(path, content, GameFixture.New);

    private static byte[] Bytes(params short[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] CreateWave(short kind, short channels, int rate, short blockSize, short bits, byte[] formatExtra, byte[] data, int length = 0, byte[]? extra = null)
    {
        byte[] format = [.. Bytes(kind, channels), .. BitConverter.GetBytes(rate), .. BitConverter.GetBytes(rate * blockSize), .. Bytes(blockSize, bits), .. formatExtra];
        byte[] body = [.. extra ?? [], .. Chunk("fmt ", format), .. length > 0 ? Chunk("fact", BitConverter.GetBytes(length)) : [], .. Chunk("data", data)];
        return [.. Chunk("RIFF", [.. "WAVE"u8, .. body])];

        static byte[] Chunk(string name, byte[] content) =>
            [.. Encoding.ASCII.GetBytes(name), .. BitConverter.GetBytes(content.Length), .. content, .. content.Length % 2 == 1 ? new byte[1] : []];
    }
}
