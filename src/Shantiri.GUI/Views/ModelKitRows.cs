using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zestaw na liście jednostek.</summary>
internal sealed record KitRow(string Folder, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Miejsce na część główną albo grupa dodatków.</summary>
/// <param name="Section">Nagłówek, pod którym wiersz leży na liście.</param>
/// <param name="Id">Znacznik miejsca albo null, gdy to dodatki.</param>
/// <param name="Group">Znacznik grupy dodatków. Null także wtedy, gdy zestaw nie ma jeszcze żadnego.</param>
/// <param name="Current">Co jest tam teraz.</param>
/// <param name="Color">Klucz koloru z motywu albo null.</param>
/// <param name="Count">Liczba części w zestawie razem z oryginalną.</param>
internal sealed record SlotRow(string Section, string? Id, string? Group, string Name, string Current, string? Color, string Count, PartPicture? Picture)
{
    /// <summary>W tym miejscu model nie ma nic.</summary>
    public bool IsEmpty { get; init; }

    /// <summary>Losowanie tego nie zmienia.</summary>
    public bool IsLocked { get; init; }
    public bool CanLock { get; init; }

    /// <summary>Na liście jest część dodana niedawno, której nikt jeszcze nie założył.</summary>
    public bool HasNew { get; init; }

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}: {Current}{(HasNew ? ", są nowe części" : "")}";
}

/// <summary>Część do wyboru.</summary>
/// <param name="Id">Znacznik własnej części, <see cref="KitLook.None"/>, gdy miejsce ma być puste, albo null dla części z gry.</param>
internal sealed record PartTile(string? Id, string Name, bool IsChosen, PartPicture? Picture)
{
    /// <summary>Dodana niedawno i jeszcze niezałożona.</summary>
    public bool IsNew { get; init; }

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => IsChosen ? $"{Name}, wybrane" : IsNew ? $"{Name}, nowa" : Name;
}

/// <summary>Model, z którego można wziąć części.</summary>
internal sealed record RelativeRow(ModelRelative Relative)
{
    public string Name => Relative.Copy is null ? Relative.Model.ShortName : $"{Relative.Model.ShortName} z moda";
    public string Fit => $"{(Relative.Share > 0.98f ? "Pasuje w całości" : Relative.Share > 0.8f ? "Pasuje prawie w całości" : "Pasuje częściowo")}: {Relative.Shared} z {Relative.Bones} kości";
    public string Folder => Relative.Model.Folder;
    public override string ToString() => $"{Name}, {Fit}";
}

/// <summary>Część innej jednostki do wyboru.</summary>
/// <param name="section">Nagłówek, pod którym leży.</param>
/// <param name="info">Dopisek do nazwy w dymku.</param>
/// <param name="openPoints">W ilu punktach krawędź części z gry nie styka się z ciałem.</param>
/// <param name="take">Przelicza część z zestawu użytkownika. Null, gdy to część z gry, bo ta jest już przeliczona.</param>
// Klasa, bo lista gubi pozycje, których skrót zmienia się po zaznaczeniu.
internal sealed class BorrowTile(string section, string name, string info, KitPart part, int openPoints, PartPicture picture, Func<ModelKit, PartCheck>? take, Action changed)
{
    public string Section => section;
    public string Name => name;
    public KitPart Part => part;
    public int OpenPoints => openPoints;
    public PartPicture Picture => picture;
    public Func<ModelKit, PartCheck>? Take => take;

    /// <summary>Wersja modelu z moda, z której jest ta część. Zestaw musi ją dostać razem z częścią.</summary>
    public ModelCopy? Copy { get; init; }

    public bool IsChosen
    {
        get;
        set
        {
            field = value;
            changed();
        }
    }

    public override string ToString() => $"{name}, {info}";
}

internal sealed record VariantRow(string Name, string Info, bool IsShown, PartPicture Picture)
{
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Miejsce do wyboru dla nowej części.</summary>
/// <param name="Id">Null oznacza dodatek.</param>
internal sealed record SlotChoice(string? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Kość do wyboru dla dodatku.</summary>
/// <param name="Id">Nazwa z gry.</param>
internal sealed record MotionBone(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Fragment części do malowania.</summary>
/// <param name="Spot">Null oznacza całą część.</param>
/// <param name="Image">Wycinek tekstury albo null.</param>
internal sealed record FragmentRow(TextureSpot? Spot, string Name, string Share, BitmapSource? Image)
{
    private const int LargestImage = 96;

    public bool IsWhole => Spot is null;
    public override string ToString() => IsWhole ? Name : $"{Name}, {Share} części";

    /// <summary>Wycinek rozjaśniony tak, jak robi to światło w grze.</summary>
    public static BitmapSource CreateImage(TextureImage picture) => ContentPreview.CreateImage(picture with
    {
        Pixels = [.. picture.Pixels.Select((value, i) => i % 4 == 3 ? value : (byte)Math.Min(255, value * SampleRow.GameLight))],
    }, hasAlpha: true, LargestImage);
}

/// <summary>Kolor części do zmiany.</summary>
/// <param name="Source">Kolor z pliku części.</param>
/// <param name="Target">Kolor, który część ma teraz.</param>
internal sealed record ColorRow(string Source, string Target, string Share)
{
    public string SourceShown => SampleRow.Light(Source);
    public string TargetShown => SampleRow.Light(Target);
    public bool IsChanged => Source != Target;
    public override string ToString() => $"Kolor, {Share} części{(IsChanged ? ", zmieniony" : "")}";
}

/// <summary>Gotowy kolor.</summary>
internal sealed record SampleRow(string Name, string Color)
{
    // Tyle mniej więcej rozjaśnia teksturę światło w grze, więc próbka wygląda jak na modelu.
    public const float GameLight = 1.4f;

    public string Shown => Light(Color);
    public override string ToString() => Name;

    public static string Light(string color) => KitDye.Format(KitDye.Parse(color) * GameLight);
}

internal enum CheckState
{
    Good,
    Warning,
    Error,
}

/// <summary>Wynik jednego sprawdzenia nowej części.</summary>
internal sealed record CheckRow(CheckState State, string Text)
{
    /// <summary>Znak mówi to samo co kolor.</summary>
    public string Mark => State switch { CheckState.Good => "✓", CheckState.Warning => "!", _ => "✕" };
    public override string ToString() => $"{(State switch { CheckState.Good => "Dobrze", CheckState.Warning => "Uwaga", _ => "Błąd" })}: {Text}";

    public static IEnumerable<CheckRow> Create(PartCheck check, int originalTriangles)
    {
        if (check.Slot is not null)
            yield return check.EdgePoints == 0 ? new(CheckState.Good, "To miejsce nie ma krawędzi cięcia, więc nie ma czego dopasowywać.")
                : check.OpenPoints == 0 ? new(CheckState.Good, $"Krawędź zgadza się z resztą modelu we wszystkich punktach ({check.EdgePoints}).")
                : new(CheckState.Warning, $"W {check.OpenPoints} z {check.EdgePoints} punktów krawędzi część nie styka się z resztą modelu, więc może tam być szpara. "
                    + "Włącz dociąganie krawędzi albo popraw część w Blenderze.");
        if (check.Bones.Count > 0)
            yield return new(CheckState.Good, $"Rusza się razem z kośćmi: {JoinShort(check.Bones)}.");
        yield return new(CheckState.Good, $"Trójkąty: {check.Triangles:N0}{(originalTriangles > 0 ? $". Część z gry ma ich {originalTriangles:N0}" : "")}.");
        if (check.Textures.Count > 0)
            yield return new(CheckState.Good, $"Tekstury: {string.Join(", ", check.Textures)}.");
        foreach (var note in check.Notes.OrderByDescending(note => note.IsProblem))
            yield return new(note.IsProblem ? CheckState.Error : CheckState.Warning, note.Text);
    }

    public static string JoinShort(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" i {ResourceText.Count(names.Count - 5, "inna", "inne", "innych")}" : "");
}

/// <summary>Poprzednie i cofnięte wersje jednej rzeczy.</summary>
internal sealed class History<T>
{
    private readonly Stack<T> _past = [], _future = [];

    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;

    /// <param name="before">Wersja sprzed zmiany.</param>
    public void Add(T before)
    {
        _past.Push(before);
        _future.Clear();
    }

    public T Undo(T current)
    {
        _future.Push(current);
        return _past.Pop();
    }

    public T Redo(T current)
    {
        _past.Push(current);
        return _future.Pop();
    }

    public void Clear()
    {
        _past.Clear();
        _future.Clear();
    }
}
