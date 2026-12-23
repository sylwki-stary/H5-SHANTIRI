namespace Shantiri.Core;

/// <summary>Zegar jednej animacji.</summary>
public sealed class PlaybackClock
{
    /// <summary>Długość klipu w sekundach.</summary>
    public float Duration { get; init; }

    /// <summary>Tempo, razem z przyspieszeniem zapisanym w animacji.</summary>
    public float Speed { get; set; } = 1;
    public bool IsLooped { get; set; }

    /// <summary>Miejsce w klipie, od zera do końca.</summary>
    public float Time { get; set => field = Math.Clamp(value, 0, Duration); }

    /// <summary>Ile razy klip już się powtórzył.</summary>
    public int Repeats { get; private set; }

    /// <summary>Przesuwa zegar. Zwraca fałsz, gdy klip bez pętli dobiegł końca.</summary>
    // H5-Render: docs/pseudocode/granny-sampling.md §2 (granny2.dll 50016B50)
    public bool Advance(float seconds)
    {
        var time = Time + seconds * Speed;
        if (Duration <= 0 || (!IsLooped && time >= Duration))
        {
            Time = Duration;
            return false;
        }
        Repeats += (int)(time / Duration);
        Time = time % Duration;
        return true;
    }
}
