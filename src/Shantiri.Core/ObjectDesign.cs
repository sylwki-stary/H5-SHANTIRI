using System.Numerics;
using System.Text.RegularExpressions;

namespace Shantiri.Core;

public enum EffectPartKind
{
    Particles,
    Light,
    Model,
}

/// <summary>Klocek efektu: cząsteczki, światło albo model, z ustawieniami, które można zmienić.</summary>
/// <param name="Source">Obiekt ParticleInstance, LightInstance albo ModelInstance z gry. Program go nie zmienia.</param>
/// <param name="Speed">Tempo nagrania.</param>
public sealed partial record EffectPart(EffectPartKind Kind, string Name, ResourceObject Source, EffectPlace Place, float Speed)
{
    /// <summary>Kości, do których gra umie przyczepić ten klocek. Światło nie ma pola z nazwą, tylko numer kości EffectN.</summary>
    // H5-Render: docs/pseudocode/attachments.md §1 i §2, VA 00B721A0
    public IEnumerable<string> FindBones(SkeletonContent? skeleton)
    {
        var bones = skeleton?.Bones.Select(bone => bone.Name).Where(name => name.Length > 0).Distinct() ?? [];
        return Kind == EffectPartKind.Light ? bones.Where(name => NumberedBone().IsMatch(name)) : bones;
    }

    /// <summary>Wielkość liter ma znaczenie, tak jak w grze.</summary>
    // H5-Render: docs/pseudocode/attachments.md §2, VA 00893D10
    public bool MissesBone(SkeletonContent? skeleton) => Place.Bone.Length > 0 && skeleton?.Bones.Any(bone => bone.Name == Place.Bone) != true;

    [GeneratedRegex("^Effect[1-9][0-9]{0,8}$")]
    private static partial Regex NumberedBone();
}

/// <summary>Efekt odczytany z gry i rozłożony na klocki.</summary>
/// <param name="Problems">Czego nie udało się odczytać.</param>
public sealed record EffectBlocks(string Name, IReadOnlyList<EffectPart> Parts, IReadOnlyList<string> Problems);

/// <param name="Id">Numer w obrębie obiektu. Nie zmienia się przy edycji.</param>
/// <param name="Clip">Klucz animacji, do której należy efekt.</param>
public sealed record DesignEffect(int Id, string Name, string Clip, IReadOnlyList<EffectPart> Parts);

/// <summary>Nowy efekt animacji, do zapisania w modzie.</summary>
/// <param name="Parts">Klocki efektu. Bez nich animacja traci efekt.</param>
public sealed record ClipEffect(ModelAnimation Clip, IReadOnlyList<EffectPart> Parts);

/// <param name="Effect">Efekt, którego dotyczy problem.</param>
/// <param name="IsBlocking">Gra nie przyjmie takiego obiektu, więc trzeba to poprawić przed zapisem.</param>
/// <param name="IsConflict">Kilka efektów ma tę samą animację. Rozwiązuje to ich połączenie.</param>
public sealed record DesignProblem(int Effect, string Text, bool IsBlocking, bool IsConflict = false);

/// <summary>
/// Składany obiekt: jego animacje i ich efekty. Jest niezmienny, a każda zmiana daje nowy opis, więc cofanie to powrót do poprzedniego.
/// Pliki gry pozostają bez zmian.
/// </summary>
/// <param name="Clips">Wynik <see cref="FindClips"/>.</param>
public sealed record ObjectDesign(IReadOnlyList<ModelAnimation> Clips, IReadOnlyList<DesignEffect> Effects)
{
    public static ObjectDesign Empty { get; } = new([], []);

    /// <summary>Gra może znać jedną animację pod kilkoma nazwami. Tu zostaje jedna pozycja ze wszystkimi nazwami.</summary>
    public static IReadOnlyList<ModelAnimation> FindClips(IEnumerable<ModelAnimation> animations) =>
    [
        .. animations.GroupBy(animation => animation.Key, StringComparer.OrdinalIgnoreCase)
            .Select(same => same.First() with { Name = string.Join(", ", same.Select(animation => animation.Name).Distinct()) }),
    ];

    /// <summary>Klocki, które grają razem z klipem.</summary>
    public IReadOnlyList<EffectPart> GetParts(string clip) => [.. Effects.Where(effect => IsSame(effect.Clip, clip)).SelectMany(effect => effect.Parts)];

    public ObjectDesign Add(string name, string clip, IReadOnlyList<EffectPart> parts) =>
        this with { Effects = [.. Effects, new(NextId, name, clip, parts)] };

    public ObjectDesign Remove(int effect) => this with { Effects = [.. Effects.Where(item => item.Id != effect)] };

    public ObjectDesign SetClip(int effect, string clip) => Change(effect, item => item with { Clip = clip });

    public ObjectDesign SetPart(int effect, int index, EffectPart part) =>
        Change(effect, item => item with { Parts = [.. item.Parts.Select((old, i) => i == index ? part : old)] });

    /// <summary>Razem z ostatnim klockiem znika cały efekt.</summary>
    public ObjectDesign RemovePart(int effect, int index) => Effects.First(item => item.Id == effect).Parts.Count == 1
        ? Remove(effect)
        : Change(effect, item => item with { Parts = [.. item.Parts.Where((_, i) => i != index)] });

    /// <summary>Zbiera w jeden wszystkie efekty, które mają tę samą animację co ten.</summary>
    public ObjectDesign MergeClip(int effect)
    {
        var clip = Effects.First(item => item.Id == effect).Clip;
        return Merge([.. Effects.Where(item => IsSame(item.Clip, clip)).Select(item => item.Id)]);
    }

    /// <summary>Zbiera klocki kilku efektów w pierwszym z nich. Klip też pochodzi z pierwszego.</summary>
    public ObjectDesign Merge(IReadOnlyCollection<int> effects)
    {
        DesignEffect[] merged = [.. Effects.Where(effect => effects.Contains(effect.Id))];
        if (merged.Length < 2)
            return this;
        var whole = merged[0] with
        {
            Name = string.Join(" + ", merged.Select(effect => effect.Name)),
            Parts = [.. merged.SelectMany(effect => effect.Parts)],
        };
        return this with { Effects = [.. Effects.Except(merged[1..]).Select(effect => effect.Id == whole.Id ? whole : effect)] };
    }

    /// <summary>
    /// Dokłada klocki efektu do każdego innego klipu. Efekt jednostki należy w grze do animacji, więc tylko tak widać go stale.
    /// </summary>
    // H5-Render: docs/pseudocode/attachments.md §5, VA 00B1A260
    public ObjectDesign AddToAllClips(int effect)
    {
        var added = Effects.First(item => item.Id == effect);
        var result = this;
        foreach (var clip in Clips.Where(clip => !IsSame(clip.Key, added.Clip)))
            result = result.Effects.FirstOrDefault(item => IsSame(item.Clip, clip.Key)) is { } present
                ? result.Change(present.Id, item => item with { Name = $"{item.Name} + {added.Name}", Parts = [.. item.Parts, .. added.Parts] })
                : result.Add(added.Name, clip.Key, added.Parts);
        return result;
    }

    public IReadOnlyList<DesignProblem> FindProblems(SkeletonContent? skeleton)
    {
        var problems = new List<DesignProblem>();
        foreach (var same in Effects.GroupBy(effect => effect.Clip, StringComparer.OrdinalIgnoreCase))
        {
            if (FindClip(same.Key) is not { } clip)
                problems.AddRange(same.Select(effect => new DesignProblem(effect.Id, $"Obiekt nie ma już animacji, do której należy efekt {effect.Name}.", true)));
            else if (same.Count() > 1)
                problems.Add(new(same.First().Id, $"Animacja {clip.Name} może mieć tylko jeden efekt, a ma {same.Count()}.", true, IsConflict: true));
        }
        foreach (var effect in Effects)
            foreach (var part in effect.Parts)
            {
                // Bez takiej kości gra bierze pierwszą, czyli korzeń (H5-Render: docs/pseudocode/attachments.md §3, VA 00895140).
                if (part.MissesBone(skeleton))
                    problems.Add(new(effect.Id, $"Szkielet nie ma kości {part.Place.Bone}. Klocek {part.Name} trafi w grze na korzeń, zwykle przy stopach.", false));
                // H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0
                if (part.Kind == EffectPartKind.Model && part.Source.Find("SkelAnim")?.Link is { IsMissing: true })
                    problems.Add(new(effect.Id, $"Gra nie ma animacji modelu {part.Name}, więc może odrzucić cały efekt {effect.Name}.", false));
            }
        return problems;
    }

    /// <summary>Animacje, których efekt różni się od pierwotnego. Zapis zmienia tylko je.</summary>
    public IReadOnlyList<ClipEffect> FindChanges(ObjectDesign original) =>
    [
        .. Clips.Select(clip => new ClipEffect(clip, GetParts(clip.Key))).Where(effect => !effect.Parts.SequenceEqual(original.GetParts(effect.Clip.Key))),
    ];

    public ModelAnimation? FindClip(string key) => Clips.FirstOrDefault(clip => IsSame(clip.Key, key));

    private int NextId => Effects.Select(effect => effect.Id).DefaultIfEmpty(0).Max() + 1;

    private ObjectDesign Change(int effect, Func<DesignEffect, DesignEffect> change) =>
        this with { Effects = [.. Effects.Select(item => item.Id == effect ? change(item) : item)] };

    private static bool IsSame(string clip, string other) => clip.Equals(other, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Obrót jako trzy kąty w stopniach: najpierw wokół osi X, potem Y, na końcu Z.</summary>
public static class RotationAngles
{
    public static Quaternion ToRotation(Vector3 degrees)
    {
        var half = degrees * (MathF.PI / 360);
        return Quaternion.Normalize(Around(Vector3.UnitZ, half.Z) * Around(Vector3.UnitY, half.Y) * Around(Vector3.UnitX, half.X));

        static Quaternion Around(Vector3 axis, float half) => new(axis * MathF.Sin(half), MathF.Cos(half));
    }

    public static Vector3 FromRotation(Quaternion rotation)
    {
        if (rotation.LengthSquared() == 0)
            return default;
        var (x, y, z, w) = Quaternion.Normalize(rotation);
        var sine = Math.Clamp(2 * (w * y - z * x), -1, 1);
        // Przy obrocie Y o 90 stopni osie X i Z się pokrywają, więc cały ich obrót trafia do X.
        var radians = MathF.Abs(sine) > 0.99999f
            ? new Vector3(2 * MathF.Atan2(x, w), MathF.CopySign(MathF.PI / 2, sine), 0)
            : new(MathF.Atan2(2 * (w * x + y * z), 1 - 2 * (x * x + y * y)), MathF.Asin(sine), MathF.Atan2(2 * (w * z + x * y), 1 - 2 * (y * y + z * z)));
        return radians * (180 / MathF.PI);
    }

    private static void Deconstruct(this Quaternion value, out float x, out float y, out float z, out float w) =>
        (x, y, z, w) = (value.X, value.Y, value.Z, value.W);
}
