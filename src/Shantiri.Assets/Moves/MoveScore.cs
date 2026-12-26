using System.Buffers.Binary;
using System.Globalization;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Moves;

/// <summary>
/// Dźwięk i efekt zmienionego ruchu. Gra zaczyna je razem z klipem i nie zna innego momentu, więc przesunięty dźwięk jest nowym nagraniem, a efekt dostaje
/// opóźnienie w każdej swojej części.
/// </summary>
// H5-Render: docs/pseudocode/sound.md §11, VA 00B1A260; docs/engine/13a-effect-functions.md (pole Offset)
internal sealed class MoveScore
{
    private const float Unnoticed = 0.02f;
    private const int WaveHeader = 44;

    private readonly ResourceLibrary _clean;
    private readonly List<(ModelAnimation Animation, AnimationContent Content, float Sound, float Effect)> _parts = [];
    private readonly bool _isJoined, _isNew;

    /// <param name="find">Animacja z gry według klucza.</param>
    /// <param name="isNew">Ruchu nie ma w grze, więc jego opis nie prowadzi jeszcze do żadnego dźwięku ani efektu.</param>
    public MoveScore(ResourceLibrary clean, MixedMove source, MoveEdit edit, Func<string, (ModelAnimation Animation, AnimationContent Content)> find, bool isNew = false)
    {
        (_clean, _isNew) = (clean, isNew);
        _isJoined = source.Segments.Count > 1;
        var timing = new MoveTiming(source.Content.Clip, edit);
        var pace = source.Content.SpeedFactor > 0 ? source.Content.SpeedFactor : 1;
        foreach (var (index, segment) in source.Segments.Index())
        {
            var (animation, content) = find(segment.Move);
            // Dźwięk i efekt idą zwykłym zegarem, a nie czasem klipu.
            var shift = edit.FollowsHit && segment.Hit is { } hit && timing.Markers.FirstOrDefault(marker => marker.Index == hit.Index && marker.Marker is not null) is { Marker: { } marker }
                ? marker.Time / pace - hit.Time / (content.SpeedFactor > 0 ? content.SpeedFactor : 1)
                : index == 0 ? 0 : timing.ToNew(segment.Start) / pace;
            _parts.Add((animation, content, Round(shift + edit.SoundShift), Round(shift + edit.EffectShift)));
        }

        static float Round(float shift) => Math.Abs(shift) < Unnoticed ? 0 : shift;
    }

    /// <summary>Dźwięki, które da się przesunąć. Zapętlony gra przez cały czas, więc nie ma swojej chwili.</summary>
    private IEnumerable<(ModelAnimation Animation, GameSound Sound, float Shift)> Sounds => _parts.Where(part => part.Content.Sound is { IsLooped: false }).Select(part => (part.Animation, part.Content.Sound!, part.Sound));

    private bool ChangesSound => _isJoined || _isNew ? Sounds.Any() : Sounds.Any(sound => sound.Shift != 0);
    private bool ChangesEffect => _parts.Index().Any(part => part.Item.Content.Effect is not null && (_isNew || part.Index > 0 || part.Item.Effect != 0 && HasEnd(part.Item.Content.Effect)));

    /// <summary>Zapętlony dźwięk, który nowy ruch bierze od ruchu, od którego zaczyna.</summary>
    private GameSound? Loop => _isNew && !ChangesSound ? _parts[0].Content.Sound : null;

    public bool IsChanged => ChangesSound || ChangesEffect || Loop is not null;

    /// <summary>Animacja z dźwiękiem i efektem w nowych chwilach, taka jak po zapisie.</summary>
    public AnimationContent Put(AnimationContent content) => content with
    {
        Sound = ChangesSound ? CreateSound() : content.Sound,
        Effect = ChangesEffect ? CreateEffect() : content.Effect,
    };

    /// <summary>Pola opisu animacji, które prowadzą do nowego dźwięku i efektu.</summary>
    /// <param name="path">Początek ścieżki nowych plików.</param>
    /// <param name="files">Dostaje nowe pliki.</param>
    public IEnumerable<(string Name, string Element)> Write(string path, Dictionary<string, byte[]> files)
    {
        if (Loop is { } loop)
            yield return ("Sound", ObjectText.CreateLink("Sound", WriteSound(loop, _parts[0].Animation, $"{path}.(Sound).xdb", files), "Sound"));
        if (ChangesSound)
            yield return ("Sound", CreateSound() is { } sound ? ObjectText.CreateLink("Sound", WriteSound(sound, Sounds.First().Animation, $"{path}.(Sound).xdb", files), "Sound") : "<Sound/>");
        if (!ChangesEffect)
            yield break;
        var target = $"{path}.(Effect).xdb";
        files[target] = new EffectWriter(_clean, target).Write([.. _parts.Index().Where(part => part.Item.Content.Effect is not null).SelectMany(part => FindEffectParts(part.Item.Animation, part.Item.Effect, part.Index > 0))],
            SceneReader.TryRead(() => _clean.ReadObject(_clean.ReadObject(_parts[0].Animation.Field)?.Find("Effect"))));
        yield return ("Effect", ObjectText.CreateLink("Effect", target, "Effect"));
    }

    /// <summary>Jedno nagranie ze wszystkich dźwięków, każdy od swojej chwili. Null, gdy nic z nich nie zostało.</summary>
    private GameSound? CreateSound()
    {
        var pattern = Sounds.First().Sound;
        var (channels, rate) = (pattern.Content.Channels, Sounds.Max(sound => sound.Sound.Content.Rate));
        var length = Sounds.Max(sound => (int)MathF.Ceiling((sound.Shift + sound.Sound.Content.Duration) * rate));
        if (length <= 0)
            return null;
        var sum = new float[length * channels];
        foreach (var (_, sound, shift) in Sounds)
        {
            var content = sound.Content;
            var volume = pattern.Volume > 0 ? sound.Volume / pattern.Volume : 1;
            for (var frame = Math.Max(0, (int)(shift * rate)); frame < length; frame++)
            {
                var place = ((float)frame / rate - shift) * content.Rate;
                if (place < 0)
                    continue;
                var at = (int)place;
                if (at >= content.Length)
                    break;
                for (var channel = 0; channel < channels; channel++)
                    sum[frame * channels + channel] += volume * float.Lerp(Get(content, at, channel, channels), Get(content, Math.Min(at + 1, content.Length - 1), channel, channels), place - at);
            }
        }
        return pattern with { Content = new(channels, rate, [.. sum.Select(value => (short)Math.Clamp(MathF.Round(value), short.MinValue, short.MaxValue))], "WAV, 16 bitów") };

        // Dźwięk o innej liczbie kanałów dopasowuje się do pierwszego.
        static float Get(SoundContent content, int frame, int channel, int channels)
        {
            var samples = content.Samples.AsSpan(frame * content.Channels, content.Channels);
            if (channels > 1 || content.Channels == 1)
                return samples[Math.Min(channel, samples.Length - 1)];
            var total = 0f;
            foreach (var sample in samples)
                total += sample;
            return total / samples.Length;
        }
    }

    private string WriteSound(GameSound sound, ModelAnimation source, string target, Dictionary<string, byte[]> files)
    {
        var id = ModelEdits.CreateId(target);
        files[$"bin/Sounds/{id}"] = WriteWave(sound.Content);
        // Nowe nagranie słychać z daleka tak samo jak to, które zastępuje.
        var pattern = _clean.ReadObject(source.Field)?.Find("Sound") is { Link: { File: { } known, ObjectId: null } } ? known : null;
        var text = pattern is null ? new XdbText(new(target, ResourceKind.Other, []), System.Text.Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Sound>\r\n\t<Loop>{(sound.IsLooped ? "true" : "false")}</Loop>\r\n\t<Is3D>{(sound.IsPlaced ? "true" : "false")}</Is3D>\r\n\t<MinDistance>{sound.MinDistance}</MinDistance>\r\n\t<MaxDistance>{sound.MaxDistance}</MaxDistance>\r\n\t<VolumeBase>{sound.Volume}</VolumeBase>\r\n</Sound>\r\n")))
            : new XdbText(new(target, ResourceKind.Other, []), new XdbText(pattern, _clean.Read(pattern, bytes => bytes)).Write(keepsFolder: false));
        FileImporter.SetRecording(new(text, text.Root), id);
        files[target] = text.Write(keepsFolder: true);
        return target;
    }

    private static byte[] WriteWave(SoundContent content)
    {
        var size = content.Samples.Length * sizeof(short);
        var file = new byte[WaveHeader + size];
        var block = content.Channels * sizeof(short);
        "RIFF"u8.CopyTo(file);
        "WAVEfmt "u8.CopyTo(file.AsSpan(8));
        "data"u8.CopyTo(file.AsSpan(36));
        foreach (var (at, value) in new[] { (4, WaveHeader - 8 + size), (16, 16), (20, 1 | content.Channels << 16), (24, content.Rate), (28, content.Rate * block), (32, block | 16 << 16), (40, size) })
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        foreach (var (index, sample) in content.Samples.Index())
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(WaveHeader + index * sizeof(short)), sample);
        return file;
    }

    private EffectContent CreateEffect()
    {
        var found = _parts.Index().Where(part => part.Item.Content.Effect is not null).Select(part => (Effect: part.Item.Content.Effect!, Shift: part.Item.Effect, IsNext: part.Index > 0)).ToArray();
        return new([.. found.SelectMany(item => Move(item.Effect.Emitters, emitter => emitter.Timing, (emitter, timing) => emitter with { Timing = timing }, item.Shift, item.IsNext))],
            [.. found.SelectMany(item => Move(item.Effect.Lights, light => light.Timing, (light, timing) => light with { Timing = timing }, item.Shift, item.IsNext))])
        {
            Models = [.. found.SelectMany(item => Move(item.Effect.Models, model => model.Timing, (model, timing) => model with { Timing = timing }, item.Shift, item.IsNext))],
        };

        static IEnumerable<T> Move<T>(IEnumerable<T> items, Func<T, EffectTiming> read, Func<T, EffectTiming, T> write, float shift, bool isNext) =>
            items.Where(item => !isNext || !read(item).IsEndless).Select(item => read(item) is var timing && timing.IsEndless ? item : write(item, timing with { Offset = timing.Offset + shift }));
    }

    /// <summary>Części efektu z opóźnieniem. Część bez końca gra przez cały ruch, więc zostaje jak jest, a z dołączonych ruchów odpada.</summary>
    private IEnumerable<EffectPart> FindEffectParts(ModelAnimation animation, float shift, bool isNext)
    {
        if (_clean.ReadObject(animation.Field) is not { } source || new EffectReader(_clean).ReadBlocks(source, animation.Name) is not { } blocks)
            yield break;
        foreach (var part in blocks.Parts)
        {
            var timing = EffectReader.ReadTiming(part);
            if (timing.IsEndless || shift == 0)
            {
                if (!isNext || !timing.IsEndless)
                    yield return part;
                continue;
            }
            var offset = new ResourceField("Offset", (timing.Offset + shift).ToString("0.###", CultureInfo.InvariantCulture), []);
            yield return part with { Source = part.Source with { Fields = [.. part.Source.Fields.Where(field => field.Name != "Offset"), offset] } };
        }
    }

    private static bool HasEnd(EffectContent effect) => effect.Emitters.Any(item => !item.Timing.IsEndless) || effect.Lights.Any(item => !item.Timing.IsEndless) || effect.Models.Any(item => !item.Timing.IsEndless);
}
