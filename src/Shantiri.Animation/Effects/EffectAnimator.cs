using System.Numerics;
using Shantiri.Animation.Clips;
using Shantiri.Core;

namespace Shantiri.Animation.Effects;

/// <summary>Liczy cząsteczki, światła i modele efektu w jednej chwili. Wynik zależy tylko od czasu, więc klip można przewijać w obie strony.</summary>
/// <param name="time">Czas klipu w bieżącym powtórzeniu.</param>
/// <param name="passed">Czas klipu, który minął wcześniej.</param>
/// <param name="findBone">Położenie kości w danej chwili klipu.</param>
internal sealed class EffectAnimator(AnimationContent animation, float time, float passed, Func<string, float, Matrix4x4> findBone)
{
    // Granica tylko dla uszkodzonych plików. Zwykłe efekty mają naraz kilka powtórzeń.
    private const int MaxCopies = 1000;

    // SpeedFactor przyspiesza sam klip, a efekt idzie zwykłym zegarem.
    // H5-Render: docs/pseudocode/animation.md (kolejka klipów i zegar efektu), VA 00B1B2F4 i 00B1D410
    private readonly float _speedFactor = animation.SpeedFactor > 0 ? animation.SpeedFactor : 1;

    /// <summary>Sekundy od początku odtwarzania.</summary>
    public float Seconds => ToSeconds(passed + time);

    public float ToSeconds(float clipTime) => clipTime / _speedFactor;

    public float ToClip(float seconds) => seconds * _speedFactor;

    // H5-Render: docs/engine/13a-effect-functions.md §4, VA 00BF4E80
    public IEnumerable<ParticleSprite> GetSprites(ParticleEmitter emitter)
    {
        var (recording, timing, scale) = (emitter.Recording, emitter.Timing, emitter.Place.Scale);
        var place = GetPlace(emitter.Place, timing, Now(timing));
        var area = emitter.WrapSize.X != 0 ? new ParticleArea(emitter.WrapSize, place) : null;
        foreach (var (age, number, isYoungest) in GetCopies(timing, recording.Duration))
        {
            var frame = age * recording.FrameRate;
            for (var i = 0; i < recording.Particles.Count; i++)
            {
                var particle = recording.Particles[i];
                // Starsze powtórzenie tylko kończy cząsteczki, które zdążyły się pojawić przed następnym.
                // H5-Render: docs/engine/13a-effect-functions.md §4. Granicą jest EndCycle, bo tę liczbę zapisuje do efektu VA 00B0FFF3.
                if (!(particle.Birth <= frame && frame < particle.Death) || (!isYoungest && particle.Birth > timing.EndCycle * recording.FrameRate))
                    continue;
                var color = KeySampler.Read(particle.Color, frame);
                var picture = KeySampler.Read(particle.Picture, frame);
                if ((color & 0xF8F8F8F8) == 0 || picture >= emitter.Pictures.Count || emitter.Pictures[picture] is not { } image)
                    continue;

                // Kilka nagrań w plikach gry ma rozmiar i obrót, które nie są liczbami. Założenie: takiej cząsteczki nie widać.
                var (size, rotation) = (KeySampler.Read(particle.Size, frame), KeySampler.Read(particle.Rotation, frame));
                if (!float.IsFinite(size.X + size.Y + rotation))
                    continue;

                var from = emitter.KeepsPlace && recording.FrameRate > 0 ? GetPlaceAtBirth(emitter, age - particle.Birth / recording.FrameRate) : place;
                yield return new(image, Vector3.Transform(KeySampler.Read(particle.Position, frame), from), size * scale,
                    emitter.Pivot, rotation, color, i, number, emitter.Priority)
                {
                    Area = area is null ? null : area with { Place = from },
                    Shadow = emitter.Shadow,
                };
            }
        }
    }

    // Światło, inaczej niż cząsteczki, ma zawsze tylko najmłodsze powtórzenie.
    // H5-Render: docs/pseudocode/effects.md §5, VA 00CADA00
    public PointLight? GetLight(EffectLight light)
    {
        var (recording, timing) = (light.Recording, light.Timing);
        var age = GetAge(timing);
        if (age < 0)
            return null;
        if (timing.EndCycle > 0)
            age -= (CountCopies(timing, age) - 1) * timing.EndCycle;
        if (age < recording.Start || age >= recording.End)
            return null;
        var frame = age * recording.FrameRate;
        var position = KeySampler.Read(recording.Position, frame, clamps: false);
        return new(Vector3.Transform(position, GetPlace(light.Place, timing, Now(timing))), KeySampler.Read(recording.Radius, frame, clamps: false) * light.Place.Scale,
            KeySampler.Read(recording.Color, frame, clamps: false));
    }

    // H5-Render: docs/pseudocode/animation.md (pętla Models), VA 00B766D0; docs/pseudocode/granny-sampling.md §2 (granny2.dll 50016B50)
    // Przed swoim początkiem klip stoi na pierwszej klatce, a po ostatnim powtórzeniu na ostatniej.
    public PosedModel GetModel(EffectModel item)
    {
        var place = GetPlace(item.Place, item.Timing, Now(item.Timing));
        if (item.Clip is not { Duration: > 0 } clip)
            return new(item.Model, place, new([], [.. item.Model.Parts.Select(_ => 1f)]));

        var age = GetAge(item.Timing);
        var repeats = MathF.Floor(age / clip.Duration);
        if (!item.Timing.IsEndless)
            repeats = Math.Clamp(repeats, 0, Math.Max(0, item.Timing.CycleCount - 1));
        age = Math.Clamp(age - repeats * clip.Duration, 0, clip.Duration);
        var motion = item.Model.Skeleton is { } skeleton ? new BoneMotion(skeleton, clip, speed: 0) : null;
        return new(item.Model, place, ClipAnimator.GetPose(item.Model, clip, motion, age));
    }

    // H5-Render: docs/engine/13a-effect-functions.md §2, VA 00B10030
    private IEnumerable<(float Age, int Number, bool IsYoungest)> GetCopies(EffectTiming timing, float duration)
    {
        var age = GetAge(timing);
        if (age < 0)
            yield break;
        if (timing.EndCycle <= 0)
        {
            if (timing.CycleCount == 0)
                yield return (0, 1, true);
            else if (age < duration)
                yield return (age, 1, true);
            yield break;
        }
        var count = CountCopies(timing, age);
        age -= (count - 1) * timing.EndCycle;
        for (var i = 0; i < Math.Min(count, MaxCopies) && age < duration; i++, age += timing.EndCycle)
            yield return (age, (int)(count - i), i == 0);
    }

    private static float CountCopies(EffectTiming timing, float age)
    {
        var count = MathF.Truncate(age / timing.EndCycle) + 1;
        return timing.CycleCount == 0 ? count : Math.Min(count, timing.CycleCount);
    }

    private float GetAge(EffectTiming timing) => (Now(timing) / _speedFactor - timing.Offset) * timing.Speed;

    // W grze klip bez końca uruchamia efekt raz. Podgląd powtarza też klipy, które gra odtwarza raz, więc efekt z końcem rusza w nich od nowa,
    // a efekt bez końca trwa. To założenie podglądu, a nie zachowanie gry.
    private float Now(EffectTiming timing) => timing.IsEndless ? passed + time : time;

    // Gra zapamiętuje miejsce przy pierwszym rysowaniu cząsteczki, a tu jest to dokładna chwila jej pojawienia się.
    // Podgląd cofa chód do miejsca, więc cząsteczka musi się oddalać z prędkością chodu.
    private Matrix4x4 GetPlaceAtBirth(ParticleEmitter emitter, float life)
    {
        var now = Now(emitter.Timing);
        var birth = emitter.Timing.Speed > 0 ? Math.Max(0, now - life / emitter.Timing.Speed * _speedFactor) : now;
        return GetPlace(emitter.Place, emitter.Timing, birth) * Matrix4x4.CreateTranslation(0, (now - birth) * animation.MovementSpeed, 0);
    }

    // H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B71FD0 (miejsce części efektu) i 00B721A0 (kość)
    /// <param name="now">Chwila liczona tak jak w Now, czyli być może razem z poprzednimi powtórzeniami.</param>
    private Matrix4x4 GetPlace(EffectPlace place, EffectTiming timing, float now)
    {
        var local = Matrix4x4.CreateScale(place.Scale) * Matrix4x4.CreateFromQuaternion(place.Rotation) * Matrix4x4.CreateTranslation(place.Position);
        if (place.Bone.Length == 0)
            return local * place.Origin;
        return local * findBone(place.Bone, !timing.IsEndless ? now : now >= passed ? now - passed : now % animation.Clip.Duration);
    }
}
