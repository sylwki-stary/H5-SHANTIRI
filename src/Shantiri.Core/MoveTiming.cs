namespace Shantiri.Core;

/// <summary>Zamienia czas zmienionego ruchu na czas klipu z gry i odwrotnie.</summary>
public sealed class MoveTiming
{
    /// <summary>Znacznik chwili trafienia.</summary>
    // H5-Render: docs/engine/07-animation.md. Bez tego znacznika gra zadaje cios w połowie klipu.
    public const string Hit = "action";

    /// <summary>Od tego miejsca zaczyna się klip, gdy gra ucina nim poprzedni.</summary>
    public const string StartCut = "B_cut";

    /// <summary>W tym miejscu gra może skończyć klip wcześniej.</summary>
    public const string EndCut = "E_cut";

    // Założenie: tyle trwa samo uderzenie przed trafieniem i po nim. Gra nie zapisuje, gdzie kończy się zamach.
    private const float BeforeHit = 0.14f, AfterHit = 0.1f;
    private const float Slowest = 0.05f;

    private readonly bool _isReversed;
    private readonly float _source;
    private readonly (float From, float To, float Speed, float Start, float End)[] _phases;

    public MoveTiming(ClipContent clip, MoveEdit edit)
    {
        (_source, _isReversed) = (clip.Duration, edit.IsReversed);
        SourceMarkers = [.. clip.Markers.Index().Select(marker => edit.Markers.FirstOrDefault(moved => moved.Index == marker.Index) is { } moved
            ? marker.Item with { Time = Math.Clamp(moved.Time, 0, clip.Duration) } : marker.Item)];
        float[] hits = [.. SourceMarkers.Where(marker => marker.Text == Hit).Select(marker => marker.Time)];
        HasHit = hits.Length > 0;
        var from = HasHit ? Math.Max(0, hits.Min() - BeforeHit) : 0;
        var to = HasHit ? Math.Min(clip.Duration, hits.Max() + AfterHit) : 0;
        (float From, float To, float Speed)[] parts = HasHit ? [(0, from, edit.Windup), (from, to, edit.Strike), (to, clip.Duration, edit.Back)] : [(0, clip.Duration, 1)];
        _phases = new (float, float, float, float, float)[parts.Length];
        foreach (var (index, part) in parts.Index())
        {
            var speed = Math.Max(Slowest, part.Speed * edit.Tempo);
            var end = Duration + (part.To - part.From) / speed;
            _phases[index] = (part.From, part.To, speed, Duration, end);
            Duration = end;
        }
        // Kilka klipów z gry ma znaczniki za swoim końcem. Zostają tak samo daleko za nim, a po odwróceniu nie miałyby już miejsca.
        // Odwrócony klip kończy się tam, gdzie się zaczynał, więc miejsca cięcia zamieniają się rolami.
        Markers = [.. SourceMarkers.Index().Where(marker => !edit.IsReversed || marker.Item.Time <= clip.Duration)
            .Select(marker => (marker.Index, Marker: new ClipMarker(ToNew(marker.Item.Time) + Math.Max(0, marker.Item.Time - clip.Duration), (edit.IsReversed, marker.Item.Text) switch
        {
            (true, StartCut) => EndCut,
            (true, EndCut) => StartCut,
            _ => marker.Item.Text,
        }))).OrderBy(marker => marker.Marker.Time)];
    }

    /// <summary>Ile trwa zmieniony klip.</summary>
    public float Duration { get; }

    /// <summary>Klip mówi, kiedy trafia cios, więc zamach, uderzenie i powrót mogą mieć własne tempo.</summary>
    public bool HasHit { get; }

    /// <summary>Znaczniki w kolejności z klipu gry i w jego czasie, już po przesunięciu.</summary>
    public IReadOnlyList<ClipMarker> SourceMarkers { get; }

    /// <summary>Znaczniki zmienionego klipu według czasu, każdy z numerem z klipu gry.</summary>
    public IReadOnlyList<(int Index, ClipMarker Marker)> Markers { get; }

    /// <summary>Początek i koniec samego uderzenia w zmienionym klipie. Null, gdy klip nie ma trafienia.</summary>
    public (float From, float To)? StrikeRange => !HasHit ? null : _isReversed ? (Duration - _phases[1].End, Duration - _phases[1].Start) : (_phases[1].Start, _phases[1].End);

    /// <summary>Ta chwila klipu z gry należy do ruchu.</summary>
    public bool Covers(float source) => source >= 0 && source <= _source;

    public float ToSource(float time)
    {
        time = Math.Clamp(_isReversed ? Duration - time : time, 0, Duration);
        var phase = Array.Find(_phases, phase => time <= phase.End) is { Speed: > 0 } found ? found : _phases[^1];
        return Math.Clamp(phase.From + (time - phase.Start) * phase.Speed, 0, _source);
    }

    public float ToNew(float source)
    {
        source = Math.Clamp(source, 0, _source);
        var phase = Array.Find(_phases, phase => source <= phase.To) is { Speed: > 0 } found ? found : _phases[^1];
        var time = phase.Start + (source - phase.From) / phase.Speed;
        return Math.Clamp(_isReversed ? Duration - time : time, 0, Duration);
    }
}
