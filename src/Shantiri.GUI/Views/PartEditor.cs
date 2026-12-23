using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Kość do wyboru. Pusta nazwa oznacza cały obiekt.</summary>
internal sealed record BoneChoice(string Bone, bool IsMissing)
{
    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Bone.Length == 0 ? "Brak, cały obiekt" : IsMissing ? $"{Bone} (nie istnieje)" : Bone;
}

/// <summary>Pole z liczbą. Zmiana działa od razu, a tekst, który nie jest liczbą, niczego nie zmienia.</summary>
internal sealed class NumberField(string label, float value, float step, float min, Action<float> changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Label => label;
    public bool IsInvalid { get; private set; }

    public string Text
    {
        get;
        set
        {
            field = value;
            // Przecinek i kropka znaczą to samo.
            IsInvalid = !float.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                || !float.IsFinite(number) || number < min;
            PropertyChanged?.Invoke(this, new(null));
            if (!IsInvalid && number != Value)
                changed(Value = number);
        }
    } = value.ToString("0.###", CultureInfo.CurrentCulture);

    public float Value { get; private set; } = value;

    /// <summary>Zmienia liczbę o kilka kroków.</summary>
    public void Step(int count) => Text = Math.Max(min, Value + step * count).ToString("0.###", CultureInfo.CurrentCulture);
}

/// <summary>Ustawienia zaznaczonego klocka.</summary>
internal sealed class PartEditor : INotifyPropertyChanged
{
    private readonly SkeletonContent? _skeleton;
    private readonly Action<string, Func<EffectPart, EffectPart>> _edit;
    private EffectPart _part;

    /// <param name="place">Numer efektu i miejsce klocka w nim.</param>
    /// <param name="edit">Dostaje nazwę pola i zmianę klocka.</param>
    public PartEditor((int Effect, int Part) place, EffectPart part, SkeletonContent? skeleton, Action<string, Func<EffectPart, EffectPart>> edit)
    {
        (Place, _part, _skeleton, _edit) = (place, part, skeleton, edit);
        Bones =
        [
            new("", false), .. part.MissesBone(skeleton) ? [new(part.Place.Bone, true)] : (BoneChoice[])[],
            .. part.FindBones(skeleton).Order(StringComparer.OrdinalIgnoreCase).Select(bone => new BoneChoice(bone, false)),
        ];
        var (position, angles) = (part.Place.Position, RotationAngles.FromRotation(part.Place.Rotation));
        NumberField[] turns = [];
        turns = [Angle("X", angles.X), Angle("Y", angles.Y), Angle("Z", angles.Z)];
        Numbers =
        [
            new("X", position.X, 0.1f, float.MinValue, value => Edit("x", old => old with { Position = old.Position with { X = value } })),
            new("Y", position.Y, 0.1f, float.MinValue, value => Edit("y", old => old with { Position = old.Position with { Y = value } })),
            new("Z", position.Z, 0.1f, float.MinValue, value => Edit("z", old => old with { Position = old.Position with { Z = value } })),
            new("Skala", part.Place.Scale, 0.1f, 0, value => Edit("scale", old => old with { Scale = value })),
            // Model efektu nie ma w grze pola z prędkością.
            .. part.Kind == EffectPartKind.Model ? [] : (NumberField[])[new("Prędkość", part.Speed, 0.1f, 0, value => _edit("speed", old => old with { Speed = value }))],
            .. turns,
        ];

        NumberField Angle(string axis, float value) => new($"Obrót {axis}, °", value, 5, float.MinValue, _ => Edit("angle" + axis,
            old => old with { Rotation = RotationAngles.ToRotation(new Vector3(turns[0].Value, turns[1].Value, turns[2].Value)) }));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public (int Effect, int Part) Place { get; }
    public string Name => _part.Name;
    public string Kind => ResourceText.Kind(KindOf(_part));
    public string Warning => _part.MissesBone(_skeleton) ? $"Szkielet nie ma kości {_part.Place.Bone}. Gra użyje korzenia, więc klocek pojawi się zwykle przy stopach." : "";
    public string Note => _part.Kind switch
    {
        EffectPartKind.Light => "Światło gra umie przyczepić tylko do kości o nazwie Effect z numerem.",
        EffectPartKind.Model => "Model rusza się według własnej animacji, a nie razem z postacią.",
        _ => "",
    };

    public IReadOnlyList<BoneChoice> Bones { get; }

    public BoneChoice? Bone
    {
        get => Bones.FirstOrDefault(choice => choice.Bone == _part.Place.Bone);
        set
        {
            if (value is not null && value != Bone)
                Edit("bone", old => old with { Bone = value.Bone });
        }
    }

    public IReadOnlyList<NumberField> Numbers { get; }

    public static ResourceKind KindOf(EffectPart part) => part.Kind switch
    {
        EffectPartKind.Particles => ResourceKind.Particles,
        EffectPartKind.Light => ResourceKind.Light,
        _ => ResourceKind.Model,
    };

    /// <summary>Przyjmuje klocek po zmianie. Pola z liczbami zostają, żeby nie zgubić miejsca pisania.</summary>
    public void Update(EffectPart part)
    {
        _part = part;
        PropertyChanged?.Invoke(this, new(nameof(Bone)));
        PropertyChanged?.Invoke(this, new(nameof(Warning)));
    }

    private void Edit(string field, Func<EffectPlace, EffectPlace> change) => _edit(field, part => part with { Place = change(part.Place) });
}
