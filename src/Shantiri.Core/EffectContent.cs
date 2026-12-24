using System.Numerics;

namespace Shantiri.Core;

/// <summary>Efekt gotowy do odtworzenia: nagrania cząsteczek i świateł razem z obrazkami, a także modele.</summary>
public sealed record EffectContent(IReadOnlyList<ParticleEmitter> Emitters, IReadOnlyList<EffectLight> Lights)
{
    /// <summary>Tyle świateł naraz pada na jedną część modelu, bo tyle mieści program karty graficznej.</summary>
    public const int MaxLights = 16;

    public IReadOnlyList<EffectModel> Models { get; init; } = [];
}

/// <summary>Miejsce części efektu względem kości, a bez kości względem całego modelu.</summary>
/// <param name="Rotation">Obrót zapisany w pliku. Nie musi być znormalizowany.</param>
/// <param name="Bone">Nazwa kości albo pusty tekst, gdy efekt nie jest do żadnej przyczepiony.</param>
public sealed record EffectPlace(Vector3 Position, Quaternion Rotation, float Scale, string Bone)
{
    /// <summary>Miejsce całego efektu na scenie.</summary>
    public Matrix4x4 Origin { get; init; } = Matrix4x4.Identity;
}

/// <param name="Speed">Tempo nagrania.</param>
/// <param name="Offset">Opóźnienie w sekundach. Ujemne zaczyna nagranie od środka.</param>
/// <param name="EndCycle">Co ile sekund nagranie rusza od nowa. Zero oznacza, że gra raz.</param>
/// <param name="CycleCount">Liczba powtórzeń. Zero oznacza bez końca, a razem z EndCycle równym zero nieruchomą pierwszą klatkę.</param>
public sealed record EffectTiming(float Speed, float Offset, float EndCycle, int CycleCount)
{
    /// <summary>Efekt nie ma końca, więc trwa także przez powtórzenia animacji.</summary>
    public bool IsEndless => CycleCount == 0;

    /// <summary>W której sekundzie od początku efektu kończy się nagranie o tej długości. Tylko dla efektu z końcem.</summary>
    public float FindEnd(float duration) => Speed <= 0 ? float.PositiveInfinity
        : Offset + (duration + (EndCycle > 0 ? (CycleCount - 1) * EndCycle : 0)) / Speed;
}

/// <param name="Pictures">Obrazki, które wybiera nagranie. Null zostawia puste miejsce, żeby numery się zgadzały.</param>
/// <param name="Pivot">Przesunięcie środka cząsteczki, w częściach jej boku.</param>
/// <param name="KeepsPlace">Cząsteczka zostaje tam, gdzie się pojawiła, choć kość idzie dalej.</param>
/// <param name="Priority">Przesuwa cząsteczki w kolejności rysowania, od najdalszych do najbliższych.</param>
public sealed record ParticleEmitter(EffectPlace Place, EffectTiming Timing, ParticleRecording Recording, IReadOnlyList<EffectPicture?> Pictures,
    Vector2 Pivot, bool KeepsPlace, float Priority)
{
    /// <summary>Co ile jednostek nagranie powtarza się w poziomie i wypełnia okolicę kamery, jak deszcz i śnieg. Zero oznacza jedno miejsce.</summary>
    public Vector2 WrapSize { get; init; }

    public ParticleShadow Shadow { get; init; }
}

/// <summary>Cień cząsteczek. W plikach gry mają go korony niektórych drzew.</summary>
public enum ParticleShadow
{
    None,

    /// <summary>Kształt z obrazka, tak jak nieruchome liście.</summary>
    Shape,

    /// <summary>Pełny kwadrat, bo tak gra traktuje wszystko, co się rusza.</summary>
    Square,
}

/// <param name="Texture">Obrazek z przezroczystym brzegiem.</param>
/// <param name="TakesLightColor">Obrazek przyciemnia się razem ze światłem sceny, tak jak dym.</param>
public sealed record EffectPicture(ModelTexture Texture, bool TakesLightColor);

/// <summary>Nagranie ruchu cząsteczek.</summary>
/// <param name="Duration">Czas trwania w sekundach.</param>
/// <param name="FrameRate">Liczba klatek na sekundę.</param>
public sealed record ParticleRecording(float Duration, float FrameRate, IReadOnlyList<ParticleTrack> Particles);

/// <summary>Jedna cząsteczka. Numery klatek liczą się od początku nagrania.</summary>
/// <param name="Birth">Pierwsza klatka, w której cząsteczkę widać.</param>
/// <param name="Death">Pierwsza klatka, w której już jej nie widać.</param>
/// <param name="Rotation">Kąt w płaszczyźnie obrazu, w radianach.</param>
/// <param name="Color">Bajty od najmłodszego: niebieski, zielony, czerwony, krycie.</param>
/// <param name="Picture">Numer obrazka.</param>
public sealed record ParticleTrack(int Birth, int Death, KeyTrack<Vector3> Position, KeyTrack<float> Rotation, KeyTrack<Vector2> Size,
    KeyTrack<uint> Color, KeyTrack<ushort> Picture);

/// <summary>Wartości w wybranych klatkach, po kolei. Zawsze jest co najmniej jedna.</summary>
public sealed record KeyTrack<T>(short[] Frames, T[] Values);

/// <summary>Światło, które porusza się razem z efektem i oświetla model.</summary>
public sealed record EffectLight(EffectPlace Place, EffectTiming Timing, LightRecording Recording);

/// <summary>Model, który jest częścią efektu. Rusza się według własnego klipu, a nie razem z postacią.</summary>
/// <param name="Timing">Powtórzenia idą jedno po drugim, więc EndCycle jest tu zawsze zerem.</param>
/// <param name="Clip">Null, gdy model stoi nieruchomo.</param>
public sealed record EffectModel(EffectPlace Place, EffectTiming Timing, ModelContent Model, ClipContent? Clip);

/// <param name="Start">Od której sekundy nagrania światło świeci.</param>
/// <param name="End">Sekunda, w której gaśnie.</param>
/// <param name="Color">Czerwony, zielony i niebieski. W świetle modelu 0,25 oznacza teksturę bez zmian.</param>
public sealed record LightRecording(float FrameRate, float Start, float End, KeyTrack<Vector3> Position, KeyTrack<Vector3> Color, KeyTrack<float> Radius);

/// <summary>Cząsteczka w jednej chwili: obrazek zwrócony do kamery.</summary>
/// <param name="Size">Szerokość i wysokość w jednostkach świata.</param>
/// <param name="Pivot">Przesunięcie środka, w połowach boku.</param>
/// <param name="Rotation">Kąt w płaszczyźnie obrazu, w radianach.</param>
/// <param name="Color">Bajty od najmłodszego: niebieski, zielony, czerwony, krycie.</param>
/// <param name="Number">Numer cząsteczki w nagraniu.</param>
/// <param name="Copy">Numer powtórzenia nagrania.</param>
public readonly record struct ParticleSprite(EffectPicture Picture, Vector3 Position, Vector2 Size, Vector2 Pivot, float Rotation, uint Color,
    int Number, int Copy, float Priority)
{
    /// <summary>Obszar, w którym cząsteczka powtarza się wokół kamery, albo null.</summary>
    public ParticleArea? Area { get; init; }

    public ParticleShadow Shadow { get; init; }
}

/// <param name="Size">Bok komórki, po której cząsteczka się powtarza.</param>
/// <param name="Place">Miejsce nagrania na scenie.</param>
public sealed record ParticleArea(Vector2 Size, Matrix4x4 Place);

/// <summary>Światło punktowe w jednej chwili.</summary>
public readonly record struct PointLight(Vector3 Position, float Radius, Vector3 Color)
{
    /// <summary>Światło należy do sceny, a nie do efektu.</summary>
    public bool IsStill { get; init; }
}
