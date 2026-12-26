using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Miejsce na część, na przykład głowa.</summary>
/// <param name="Id">Stały znacznik. Nazwę można zmienić.</param>
/// <param name="IsWhole">Miejsce nie styka się z innymi, bo zajmuje całą osobną siatkę albo broń z owijkami, więc nie ma krawędzi cięcia.</param>
public sealed record KitSlot(string Id, string Name, bool IsWhole = false);

/// <summary>Część z edytora grafiki albo z modelu innej jednostki.</summary>
/// <param name="Slot">Miejsce, w którym zastępuje część z gry, albo null, gdy to dodatek nakładany na model.</param>
/// <param name="File">Nazwa pliku .glb w folderze zestawu. Pusta, gdy część ma <see cref="Origin"/> albo <see cref="IsPainted"/>.</param>
public sealed record KitPart(string Id, string Name, string? Slot, string File, int Triangles)
{
    [JsonIgnore]
    public bool IsAddition => Slot is null;

    /// <summary>Skąd program bierze część z modelu innej jednostki. Null, gdy część ma własny plik.</summary>
    public KitOrigin? Origin { get; init; }

    /// <summary>Element biblioteki, z którego jest część, albo null, gdy jest skądinąd.</summary>
    public KitSource? Source { get; init; }

    /// <summary>
    /// Kopia części z gry z tego miejsca, na przykład w innych kolorach. Zestaw nie ma jej siatki, a trójkąty bierze z cięcia, więc można je dalej
    /// zmieniać. Sam oryginał zostaje na liście bez zmian.
    /// </summary>
    public bool IsPainted { get; init; }

    /// <summary>Poprawka położenia, taka sama w każdym wyglądzie zestawu.</summary>
    public KitPlace Place { get; init; } = KitPlace.Original;

    /// <summary>Z czym rusza się część. Działa tylko tam, gdzie pozwala na to <see cref="ModelKit.CanChooseMotion"/>.</summary>
    public KitMotion Motion { get; init; } = KitMotion.FromFile;

    /// <summary>Część jest odbiciem swojego pliku na drugą stronę ciała.</summary>
    public bool IsMirrored { get; init; }

    /// <summary>Pod dodatkiem nie ma w modelu trójkątów ciała, które on całkiem zasłania.</summary>
    public bool HidesBody { get; init; }

    /// <summary>Zmienione kolory.</summary>
    public IReadOnlyList<KitDye> Dyes { get; init; } = [];

    /// <summary>Własne tekstury, najwyżej jedna na materiał.</summary>
    public IReadOnlyList<KitTexture> Textures { get; init; } = [];

    /// <summary>To, co namalowano pędzlem, najwyżej jeden obraz na materiał. Leży na teksturze i na zmienionych kolorach, a puste miejsca są przezroczyste.</summary>
    public IReadOnlyList<KitTexture> Paint { get; init; } = [];

    /// <summary>Naklejone obrazki, od spodu do wierzchu.</summary>
    public IReadOnlyList<KitDecal> Decals { get; init; } = [];

    /// <summary>Na teksturze części leży coś namalowanego albo naklejonego.</summary>
    [JsonIgnore]
    public bool HasLayers => Paint.Count + Decals.Count > 0;

    /// <summary>Zmieniony kształt.</summary>
    public KitShape Shape { get; init; } = KitShape.Original;

    /// <summary>Zmieniony materiał.</summary>
    public KitFinish Finish { get; init; } = KitFinish.Original;

    /// <summary>Efekty, które ruszają się z częścią.</summary>
    public IReadOnlyList<KitEffect> Effects { get; init; } = [];

    /// <summary>Usunięte trójkąty, po jednym bicie na każdy, tak jak w <see cref="KitOrigin.Triangles"/>. Numeruje je <see cref="PartPiece"/>.</summary>
    public byte[] Removed { get; init; } = [];

    /// <summary>Znacznik grupy dodatku z <see cref="KitGroup"/> albo null, gdy nikt go jeszcze nie ustalił.</summary>
    public string? Group { get; init; }
}

/// <summary>Wybrane części. Miejsce, którego tu nie ma, zajmuje część z gry.</summary>
public sealed record KitLook
{
    /// <summary>Wybór, który zostawia miejsce puste.</summary>
    public const string None = "";

    /// <summary>Według miejsca: znacznik własnej części albo <see cref="None"/>.</summary>
    public IReadOnlyDictionary<string, string> Choices { get; init; } = new Dictionary<string, string>();

    /// <summary>Znaczniki dodatków.</summary>
    public IReadOnlyList<string> Additions { get; init; } = [];
    public KitProportions Proportions { get; init; } = KitProportions.Original;

    /// <summary>Ujęcie dla ikony jednostki albo null, gdy zostaje ikona z gry.</summary>
    public KitIcon? Icon { get; init; }

    /// <summary>Zmienione animacje, najwyżej jedna pozycja na każdą.</summary>
    public IReadOnlyList<KitMove> Moves { get; init; } = [];

    /// <summary>Sam model jest taki, jak na początku. Ikona i ruch mogą być nowe.</summary>
    [JsonIgnore]
    public bool IsOriginal => Choices.Count == 0 && Additions.Count == 0 && Proportions.IsOriginal;

    /// <param name="part">Znacznik części, <see cref="None"/> albo null, gdy ma wrócić część z gry.</param>
    public KitLook Choose(string slot, string? part)
    {
        var choices = Choices.Where(choice => choice.Key != slot).ToDictionary();
        if (part is not null)
            choices[slot] = part;
        return this with { Choices = choices };
    }

    public KitLook Toggle(string addition) =>
        this with { Additions = Additions.Contains(addition) ? [.. Additions.Where(id => id != addition)] : [.. Additions, addition] };

    /// <summary>Wygląd bez części, której już nie ma w zestawie.</summary>
    public KitLook Without(string part) => this with
    {
        Choices = Choices.Where(choice => choice.Value != part).ToDictionary(),
        Additions = [.. Additions.Where(id => id != part)],
    };

    public bool IsSame(KitLook other) => Choices.Count == other.Choices.Count && Choices.All(choice => other.Choices.GetValueOrDefault(choice.Key) == choice.Value)
        && Additions.ToHashSet().SetEquals(other.Additions) && Proportions == other.Proportions && Icon == other.Icon
        && Moves.ToHashSet().SetEquals(other.Moves);

    public KitMove FindMove(string clip) => Moves.FirstOrDefault(move => move.Clip == clip) ?? new(clip);

    /// <summary>Zapisuje zmianę animacji. Taka, która niczego nie zmienia, znika z wyglądu.</summary>
    public KitLook WithMove(KitMove move) => this with { Moves = [.. Moves.Where(known => known.Clip != move.Clip), .. move.IsOriginal ? [] : (KitMove[])[move]] };
}

/// <summary>Zapisany wygląd jednostki.</summary>
public sealed record KitVariant(string Name, KitLook Look);

/// <summary>
/// Zestaw części jednej jednostki: przepis na pocięcie jej modelu, własne części i zapisane wyglądy. Siatki z gry tu nie ma,
/// bo program czyta ją za każdym razem z gry. Wyjątkiem jest <see cref="ModelCopy"/>.
/// </summary>
/// <param name="Model">Ścieżka modelu w grze.</param>
public sealed record ModelKit(string Name, string Model)
{
    /// <summary>Nazwa folderu zestawu.</summary>
    public string Folder { get; init; } = "";

    /// <summary>Nazwa z <see cref="ModelCopy"/>, gdy zestaw zaczyna od wersji modelu z moda. Null oznacza oryginał z gry.</summary>
    public string? Copy { get; init; }

    /// <summary>Pliki w folderze zestawu, z których korzysta.</summary>
    [JsonIgnore]
    public IReadOnlyCollection<string> Files =>
        [.. Parts.Select(part => part.File).Where(file => file.Length > 0).Concat(Parts.Select(part => part.Origin?.Copy).Append(Copy).OfType<string>())
            .Concat(Parts.SelectMany(part => part.Textures.Concat(part.Paint)).Select(texture => texture.File)).Concat(Parts.SelectMany(part => part.Decals).Select(decal => decal.File))
            .Concat(Variants.Select(variant => variant.Look).Append(Look).SelectMany(look => look.Moves).Select(move => move.Sound?.File ?? "").Where(file => file.Length > 0)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Skrót kształtu siatki, dla której powstało cięcie. Po nim widać, że mod podmienił model.</summary>
    public string Shape { get; init; } = "";
    public IReadOnlyList<KitSlot> Slots { get; init; } = [];

    /// <summary>Dla każdego trójkąta modelu numer miejsca na liście <see cref="Slots"/>.</summary>
    public byte[] Cut { get; init; } = [];
    public IReadOnlyList<KitPart> Parts { get; init; } = [];
    public IReadOnlyList<KitVariant> Variants { get; init; } = [];

    /// <summary>Wygląd, nad którym trwa praca.</summary>
    public KitLook Look { get; init; } = new();

    /// <summary>Nowy wygląd dostaje też jednostka na mapie przygody, gdzie gra ma dla niej osobny, prostszy model.</summary>
    public bool IsOnMap { get; init; } = true;

    /// <summary>Gęstszy model trafia na mapę przygody w uproszczonej kopii, która ma najwyżej tyle trójkątów. Null oznacza, że bez granicy.</summary>
    public int? MapLimit { get; init; } = UsualMapLimit;

    // Modele z gry mają na mapie poniżej tysiąca trójkątów, a w bitwie około dwóch tysięcy. Tyle wystarcza, żeby z kamery mapy nie było widać różnicy.
    public const int UsualMapLimit = 4000, LeastMapLimit = 500, MostMapLimit = 20_000;

    /// <summary>Kto dostaje zmienione ruchy, gdy ma je też inna jednostka.</summary>
    public KitReach Reach { get; init; }

    /// <summary>Znaczniki miejsc i grup dodatków, których nie rusza losowanie. Grupy mają przed sobą <see cref="GroupLock"/>.</summary>
    public IReadOnlyList<string> Locked { get; init; } = [];

    private const string GroupLock = "dodatki:";

    public bool IsLocked(string? slot, string? group) => Locked.Contains(slot ?? GroupLock + group);

    public ModelKit ToggleLock(string? slot, string? group) => this with
    {
        Locked = IsLocked(slot, group) ? [.. Locked.Where(key => key != (slot ?? GroupLock + group))] : [.. Locked, slot ?? GroupLock + group],
    };

    /// <summary>Własna część pasuje tylko do linii, dla których powstała, więc przy niej linie się nie zmieniają.</summary>
    [JsonIgnore]
    public bool IsCutLocked => Parts.Any(part => !part.IsPainted && Slots.Any(slot => slot.Id == part.Slot && !slot.IsWhole));

    /// <summary>Ile różnych wyglądów da się złożyć, bez licznia pustych miejsc.</summary>
    [JsonIgnore]
    public double Combinations => Slots.Aggregate(Math.Pow(2, Parts.Count(part => part.IsAddition)), (count, slot) => count * (1 + Parts.Count(part => part.Slot == slot.Id)));

    /// <summary>
    /// Ruch można wybrać dodatkowi i rzeczy, która nie łączy się z ciałem, na przykład broni. Część przy linii cięcia musi mieć te same wagi co reszta.
    /// </summary>
    public bool CanChooseMotion(KitPart part) => part.IsAddition || Slots.Any(slot => slot.Id == part.Slot && slot.IsWhole);

    public KitPart? FindPart(string? id) => Parts.FirstOrDefault(part => part.Id == id);

    /// <summary>Ile trójkątów modelu z gry jest w tym miejscu.</summary>
    public int CountTriangles(string slot)
    {
        var number = Slots.ToList().FindIndex(known => known.Id == slot);
        return Cut.Count(value => value == number);
    }

    public ModelKit WithoutPart(string id) => this with
    {
        Parts = [.. Parts.Where(part => part.Id != id)],
        Look = Look.Without(id),
        Variants = [.. Variants.Select(variant => variant with { Look = variant.Look.Without(id) })],
    };

    public ModelKit WithPart(KitPart part) => this with { Parts = [.. Parts.Select(known => known.Id == part.Id ? part : known)] };

    public ModelKit WithPlace(string part, KitPlace place) => FindPart(part) is { } known ? WithPart(known with { Place = place }) : this;

    /// <summary>Dokłada drugi egzemplarz dodatku. Korzysta z tego samego pliku, a położenie i ruch ma już własne.</summary>
    /// <param name="isMirrored">Kopia leży po drugiej stronie ciała.</param>
    /// <param name="bones">Nazwy kości szkieletu.</param>
    public ModelKit WithCopy(string part, bool isMirrored, IReadOnlyCollection<string> bones, out KitPart copy)
    {
        var known = Parts.First(one => one.Id == part);
        copy = known with { Id = CreateId(), Name = FindFreeName(known.Name.TrimEnd([.. "0123456789"]).TrimEnd() is { Length: > 0 } name ? name : known.Name) };
        if (isMirrored)
            copy = copy with
            {
                IsMirrored = !known.IsMirrored,
                Place = known.Place.Mirror(),
                Motion = known.Motion.Bone is { } bone ? known.Motion with { Bone = BoneSides.FindPair(bone, bones) } : known.Motion,
                Effects = [.. known.Effects.Select(effect => effect.Mirror(bones))],
            };
        return this with { Parts = [.. Parts, copy] };
    }

    /// <summary>Dokłada kopię części z gry, którą można zmieniać.</summary>
    public ModelKit WithPainted(string slot, out KitPart part)
    {
        part = new(CreateId(), FindFreeName($"{Slots.First(known => known.Id == slot).Name} z gry"), slot, "", CountTriangles(slot)) { IsPainted = true };
        return this with { Parts = [.. Parts, part] };
    }

    public static string CreateId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>Miejsca, w których model nie ma teraz nic.</summary>
    [JsonIgnore]
    public IEnumerable<KitSlot> EmptySlots => Slots.Where(slot => Look.Choices.GetValueOrDefault(slot.Id) == KitLook.None);

    /// <summary>Zapisuje wygląd pod nazwą. Istniejący wariant o tej nazwie zastępuje.</summary>
    public ModelKit WithVariant(string name)
    {
        var variant = new KitVariant(name.Trim(), Look);
        var index = Variants.ToList().FindIndex(known => known.Name.Equals(variant.Name, StringComparison.CurrentCultureIgnoreCase));
        return this with { Variants = index < 0 ? [.. Variants, variant] : [.. Variants.Select((known, i) => i == index ? variant : known)] };
    }

    /// <summary>Dokłada puste miejsce. Trójkąty dostaje od pędzla.</summary>
    public ModelKit WithSlot(string name, out string id)
    {
        var number = 1;
        while (Slots.Any(slot => slot.Id == $"slot-{number}"))
            number++;
        id = $"slot-{number}";
        return this with { Slots = [.. Slots, new(id, name.Trim())] };
    }

    /// <summary>Usuwa miejsce, w którym nie ma już trójkątów.</summary>
    public ModelKit WithoutSlot(string id)
    {
        var number = Slots.ToList().FindIndex(slot => slot.Id == id);
        return number < 0 || Cut.Contains((byte)number) ? this
            : this with { Slots = [.. Slots.Where(slot => slot.Id != id)], Cut = [.. Cut.Select(slot => slot > number ? (byte)(slot - 1) : slot)] };
    }

    /// <summary>Losowy wygląd z części zestawu. To, co jest zablokowane, zostaje takie, jak w <see cref="Look"/>.</summary>
    public KitLook Shuffle(Random random)
    {
        var look = Look;
        foreach (var slot in Slots.Where(slot => !IsLocked(slot.Id, null)))
        {
            string?[] parts = [null, .. Parts.Where(part => part.Slot == slot.Id).Select(part => part.Id)];
            look = look.Choose(slot.Id, parts[random.Next(parts.Length)]);
        }
        return look with { Additions = [.. Parts.Where(part => part.IsAddition && (IsLocked(null, KitGroup.Find(part.Group).Id) ? Look.Additions.Contains(part.Id) : random.Next(2) == 0)).Select(part => part.Id)] };
    }

    /// <summary>Nazwa, której nie ma jeszcze żadna część.</summary>
    public string FindFreeName(string name)
    {
        name = name.Trim() is { Length: > 0 } given ? given : "Część";
        var free = name;
        for (var number = 2; Parts.Any(part => part.Name.Equals(free, StringComparison.CurrentCultureIgnoreCase)); number++)
            free = $"{name} {number}";
        return free;
    }
}
