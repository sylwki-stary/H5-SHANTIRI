namespace Shantiri.Core;

/// <summary>Karta graficzna w komputerze.</summary>
/// <param name="Id">Taki sam po każdym uruchomieniu komputera.</param>
/// <param name="Memory">Własna pamięć karty w bajtach. Karta wbudowana w procesor ma jej mało, bo korzysta z pamięci komputera.</param>
/// <param name="IsReady">Program może na niej rysować od razu. Na laptopie z dwiema kartami jedna z nich może wymagać ponownego uruchomienia programu.</param>
public sealed record GraphicsCard(string Id, string Name, long Memory, bool IsReady)
{
    public const long Gigabyte = 1L << 30;

    public override string ToString() => $"{Name}, {(Memory >= Gigabyte ? $"{Math.Round((double)Memory / Gigabyte):N0} GB" : "pamięć wspólna z komputerem")}";
}

/// <summary>Na czym i jak dokładnie rysuje podgląd.</summary>
public sealed record GraphicsSettings
{
    /// <summary>Znacznik karty albo null, gdy program sam wybiera najmocniejszą.</summary>
    public string? Card { get; init; }

    /// <summary>Najwięcej próbek wygładzania krawędzi. Zero je wyłącza, a karta może umieć mniej.</summary>
    public int Smoothing { get; init; } = 4;

    /// <summary>Ile razy większy obraz powstaje, zanim program zmniejszy go do wielkości okna.</summary>
    public float Detail { get; init; } = 1;

    /// <summary>Bok mapy cienia w punktach. Gra ma domyślnie 512.</summary>
    public int ShadowSide { get; init; } = 1024;
}

/// <summary>Wybór karty graficznej i jakości podglądu.</summary>
public interface IGraphicsOptions
{
    /// <summary>Zmiana działa od następnego obrazu. Ustawienie, którego karta nie umie, zastępuje najbliższe słabsze.</summary>
    GraphicsSettings Settings { get; set; }

    /// <summary>Nazwa karty, na której powstał ostatni obraz, albo null, gdy jeszcze żaden nie powstał.</summary>
    string? CurrentCard { get; }

    /// <summary>Prawdziwe karty w komputerze, od najmocniejszej. Pusta lista, gdy system ich nie podaje.</summary>
    IReadOnlyList<GraphicsCard> FindCards();

    /// <summary>Zapisuje w ustawieniach Windows, na której karcie ma działać ten program. Bez tego laptop może ukrywać mocniejszą kartę.</summary>
    /// <param name="card">Null usuwa wybór.</param>
    /// <returns>Przyczyna niepowodzenia albo null.</returns>
    string? TellSystem(GraphicsCard? card);
}

/// <summary>Ile gotowych obrazów i części program trzyma w pamięci, żeby nie robić ich drugi raz.</summary>
public enum CacheSize
{
    /// <summary>Tym więcej, im więcej pamięci ma komputer.</summary>
    Automatic,
    Small,
    Large,
}

/// <summary>Wspólna miara zapasów w pamięci. Moduły mnożą przez nią swoje najmniejsze zapasy.</summary>
public static class CacheBudget
{
    private const int MostTimes = 32;

    /// <summary>Pamięć komputera w bajtach, z której program może korzystać.</summary>
    public static long Memory => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>Ile razy większe od najmniejszych mają być zapasy.</summary>
    public static int Times { get; private set; } = Find(CacheSize.Automatic, Memory);

    public static void Choose(CacheSize size) => Times = Find(size, Memory);

    // Założenie: najmniejsze zapasy zajmują do gigabajta, więc automatycznie program bierze najwyżej około ćwierci pamięci, a przy dużych połowę.
    public static int Find(CacheSize size, long memory) => size switch
    {
        CacheSize.Small => 1,
        CacheSize.Large => (int)Math.Clamp(memory / (2 * GraphicsCard.Gigabyte), 1, MostTimes),
        _ => (int)Math.Clamp(memory / (4 * GraphicsCard.Gigabyte), 1, MostTimes),
    };
}
