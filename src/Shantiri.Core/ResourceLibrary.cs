namespace Shantiri.Core;

/// <summary>Czyta pliki gry. Implementuje go moduł Assets.</summary>
public interface IResourceReader
{
    /// <summary>Spisuje wszystkie pliki, które gra widzi w tym folderze. Działa długo, więc wołaj poza wątkiem okna.</summary>
    IResourceLibrary Load(GameFolder game, CancellationToken cancellation);
}

/// <summary>Niezmienny spis plików gry. Można go używać z wielu wątków.</summary>
public interface IResourceLibrary
{
    /// <summary>Archiwa i katalog z plikami luzem, w kolejności, w jakiej wczytuje je gra.</summary>
    IReadOnlyList<ResourceSource> Sources { get; }

    /// <summary>Wszystkie pliki, każdy raz, bez względu na liczbę wersji.</summary>
    IReadOnlyList<ResourceFile> Files { get; }

    /// <summary>Archiwa, których nie udało się odczytać, razem z przyczyną.</summary>
    IReadOnlyList<string> Problems { get; }

    /// <summary>Nazwy podfolderów.</summary>
    /// <param name="source">Tylko foldery z tego źródła albo null, gdy ze wszystkich.</param>
    IReadOnlyList<string> GetFolders(ResourceSource? source, string folder);

    ResourceResult Find(ResourceQuery query, CancellationToken cancellation = default);

    /// <summary>Otwiera zawartość jednej wersji pliku, tylko do odczytu.</summary>
    /// <exception cref="InvalidDataException">Gra także nie odczytałaby tego pliku.</exception>
    Stream Open(ResourceFile file, ResourceVersion version);

    /// <summary>Plik o tej ścieżce albo null. Wielkość liter nie ma znaczenia.</summary>
    ResourceFile? GetFile(string path);

    /// <summary>Czyta obiekt z pliku XDB. Jak wszystkie metody poniżej, bierze wersję <see cref="ResourceFile.Shown"/>.</summary>
    /// <param name="id">Obiekt zapisany w środku pliku albo null, gdy główny.</param>
    /// <exception cref="InvalidDataException">Plik nie zawiera takiego obiektu.</exception>
    ResourceObject ReadObject(ResourceFile file, string? id = null);

    /// <summary>Obiekt zapisany w polu albo wskazany przez nie. Null, gdy pole nie prowadzi do obiektu albo gra go nie ma.</summary>
    /// <exception cref="InvalidDataException">Wskazany plik nie zawiera takiego obiektu.</exception>
    ResourceObject? ReadObject(ResourceField? field);

    /// <summary>Czyta teksturę DDS, siatkę, szkielet, klip animacji, dźwięk, tekst albo skrypt, a dla XDB jego zapis. Dla innych plików zwraca null.</summary>
    /// <param name="textureSize">Wystarczy najmniejszy poziom tekstury, którego dłuższy bok ma co najmniej tyle pikseli.</param>
    /// <exception cref="InvalidDataException">Plik jest uszkodzony albo ma format, którego gra nie obsługuje.</exception>
    ResourceContent? ReadContent(ResourceFile file, int textureSize = int.MaxValue);

    /// <summary>Dźwięk z obiektu Sound albo Music, a bez obiektu z samego pliku. Null, gdy to nie dźwięk. Czyta cały plik, więc wołaj poza wątkiem okna.</summary>
    /// <param name="source">Obiekt z pliku XDB, a dla innego pliku null.</param>
    /// <exception cref="InvalidDataException">Pliku dźwięku nie ma w grze, jest uszkodzony albo ma format, którego program nie zna.</exception>
    GameSound? ReadSound(ResourceFile file, ResourceObject? source);

    /// <summary>Czyta dźwięki sceny, razem z dźwiękami animacji jej modeli. Czego nie da się odczytać, trafia do problemów. Wołaj poza wątkiem okna.</summary>
    SceneSounds ReadSceneSounds(SceneContent scene);

    /// <summary>Nazwa, plik i miejsce obiektu sceny. Czyta pliki, więc wołaj poza wątkiem okna.</summary>
    SceneObjectFacts ReadSceneObject(SceneObject source);

    /// <summary>Plik DDS, który widać na obiekcie: na teksturze albo na czymś z polem Texture, na przykład na materiale.</summary>
    ResourceFile? FindTexture(ResourceObject source);

    /// <summary>
    /// Składa model z siatki, materiałów i tekstur. Obiekt może być modelem, siatką albo czymś, co wskazuje model, na przykład postacią,
    /// stworzeniem, bohaterem albo innym obiektem mapy. Obiekt mapy z pustym modelem dostaje pustą scenę, w której gra jego efekt.
    /// Dla animacji i zestawu animacji bierze model pierwszej postaci albo efektu, które ich używają. Efekt, cząsteczki i światło
    /// dostają pustą scenę, w której gra ich animacja, a mapa jedno ze swoich pięter. Dla innych obiektów zwraca null.
    /// </summary>
    /// <param name="underground">Które piętro mapy pokazać. Gdy mapa ma tylko jedno, jest to zawsze ono.</param>
    /// <exception cref="InvalidDataException">Model nie ma siatki, którą da się narysować.</exception>
    ModelContent? ReadModel(ResourceFile file, ResourceObject source, bool underground = false);

    /// <summary>
    /// Wyglądy, które obiekt miewa w grze, na przykład w kolorach graczy albo po rozbudowie miasta. Pierwszy to ten, który widać bez wybierania.
    /// Pusta lista, gdy obiekt ma tylko jeden wygląd. Czyta pliki, więc wołaj poza wątkiem okna.
    /// </summary>
    IReadOnlyList<ObjectVariant> FindVariants(ResourceObject source);

    /// <summary>
    /// Animacje obiektu, od jego własnych zestawów. Model, który sam żadnych nie ma, dostaje animacje postaci i efektów, które go używają,
    /// o ile spis zna powiązania. Efekt, cząsteczki i światło mają jedną: cały swój przebieg.
    /// </summary>
    IReadOnlyList<ModelAnimation> FindAnimations(ResourceFile file, ResourceObject source);

    /// <param name="parts">Klocki, które mają grać zamiast efektu zapisanego w grze, albo null, gdy ma grać ten z gry.</param>
    /// <exception cref="InvalidDataException">Animacji nie ma w grze albo jej klip jest uszkodzony.</exception>
    AnimationContent ReadAnimation(ModelAnimation animation, IReadOnlyList<EffectPart>? parts = null);

    /// <summary>
    /// Rozkłada na klocki efekt animacji, sam efekt albo pojedynczy klocek z pliku. Null, gdy obiekt żadnego nie ma.
    /// Nagrań i obrazków jeszcze nie czyta.
    /// </summary>
    /// <param name="name">Nazwa dla obiektu, który sam nie ma nazwy.</param>
    EffectBlocks? ReadEffect(ResourceObject source, string name);

    /// <summary>Światło z pliku z obiektem AmbientLight.</summary>
    /// <exception cref="InvalidDataException">Plik nie zawiera światła.</exception>
    SceneLight ReadLight(ResourceFile file);

    /// <summary>
    /// Zapisuje obiekt z nowymi efektami animacji w modzie. Pliki gry zostają bez zmian. Gdy mod już istnieje, dokłada do niego pliki.
    /// Ten spis zapisanych plików nie zna, więc potem trzeba wczytać nowy.
    /// </summary>
    /// <param name="path">Plik moda na dysku.</param>
    /// <param name="file">Obiekt, do którego należą animacje.</param>
    /// <exception cref="InvalidDataException">Nie da się złożyć działającego moda. Powód jest w treści, a plik moda się nie zmienia.</exception>
    ModSummary SaveMod(string path, ResourceFile file, IReadOnlyList<ClipEffect> effects);

    /// <summary>Odnośniki z pliku XDB, w kolejności z pliku, razem z pustymi miejscami, które program zna.</summary>
    /// <exception cref="InvalidDataException">Plik jest pusty albo uszkodzony.</exception>
    IReadOnlyList<FileLink> ReadLinks(ResourceFile file);

    /// <summary>Zawartość pliku XDB z jednym podmienionym odnośnikiem. Reszta zostaje co do bajtu, a niczego nie zapisuje.</summary>
    /// <param name="place">Z <see cref="FileLink.Place"/>.</param>
    /// <param name="target">Plik, na który ma wskazać, albo null, gdy miejsce ma być puste.</param>
    /// <param name="type">Typ obiektu, który tu pasuje.</param>
    byte[] ReplaceLink(ResourceFile file, string place, ResourceFile? target, string type);

    /// <summary>Ten sam spis, w którym te pliki wygrywają z wersjami z gry. Niczego nie zapisuje.</summary>
    /// <param name="files">Zawartość według ścieżek w grze.</param>
    IResourceLibrary WithFiles(IReadOnlyDictionary<string, byte[]> files);

    /// <summary>
    /// Przygotowuje plik z dysku: obiekt XDB razem z plikami, które wskazuje i które też są na dysku, dla tekstury i dźwięku także obraz
    /// albo nagranie, a dla modelu plik .glb. Niczego nie zapisuje.
    /// </summary>
    /// <param name="path">Plik na dysku.</param>
    /// <param name="type">Typ obiektu, który ma powstać.</param>
    /// <param name="old">Obiekt, który jest teraz w tym miejscu. Od niego nowa tekstura i dźwięk biorą ustawienia.</param>
    /// <param name="decode">Czyta obrazy inne niż DDS i PNG.</param>
    /// <param name="scale">Wielkość modelu z pliku .glb. Jeden oznacza taką, jak w pliku.</param>
    /// <exception cref="InvalidDataException">Plik tu nie pasuje albo jest uszkodzony.</exception>
    ImportedFile ImportFile(string path, string type, ResourceFile? old, Func<byte[], TextureImage>? decode = null, float scale = 1);

    /// <summary>Przygotowuje zestaw animacji z jednym ruchem pod podanymi nazwami. Niczego nie zapisuje.</summary>
    ImportedFile CreateAnimationSet(ResourceFile clip, IReadOnlyList<string> names);

    /// <summary>Wersja, którą zastąpił mod zapisany w SHANTIRI, albo null, gdy taki mod tego pliku nie zmienia.</summary>
    ResourceVersion? FindOriginal(ResourceFile file);

    /// <summary>Zawartość wersji <see cref="ResourceFile.Shown"/>.</summary>
    byte[] ReadBytes(ResourceFile file)
    {
        using var stream = Open(file, file.Shown);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// Składa pliki własnego obiektu mapy, bez zapisu na dysku. Wołaj na spisie bez plików projektu, bo obiekt ma je w <see cref="MapObjectDesign.Files"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">Nowy obiekt ma nazwę, którą zajmuje już inny, albo szablonu nie da się odczytać.</exception>
    MapObjectFiles CreateMapObject(MapObjectDesign design);

    /// <summary>
    /// Zapisuje własny obiekt mapy w modzie, na tych samych zasadach co <see cref="CreateMapObject"/>. Obiekt i pliki szablonu zostają bez zmian. Gdy mod już istnieje, dokłada do niego pliki.
    /// Ten spis zapisanych plików nie zna, więc potem trzeba wczytać nowy.
    /// </summary>
    /// <param name="path">Plik moda na dysku.</param>
    /// <exception cref="InvalidDataException">Nie da się złożyć działającego moda. Powód jest w treści, a plik moda się nie zmienia.</exception>
    MapObjectFiles SaveMapObject(string path, MapObjectDesign design);

    /// <summary>Zapisuje na dysku kopię jednej wersji pliku, z jej datą. Istniejący plik zastępuje.</summary>
    /// <exception cref="InvalidDataException">Gra także nie odczytałaby tego pliku.</exception>
    void SaveCopy(ResourceFile file, ResourceVersion version, string path);

    /// <summary>
    /// Zapisuje kopie całego folderu razem z podfolderami, w nowym folderze o tej samej nazwie. Niczego nie zastępuje. Plik, którego nie da się
    /// zapisać, trafia do problemów, a reszta idzie dalej. Działa długo, więc wołaj poza wątkiem okna.
    /// </summary>
    /// <param name="source">Źródło, z którego są wersje plików, albo null, gdy mają być te, które wczyta gra.</param>
    /// <param name="target">Folder na dysku, w którym powstanie nowy.</param>
    /// <param name="progress">Dostaje liczbę zapisanych plików.</param>
    /// <param name="cancellation">Przerywa między plikami. Zapisane zostają.</param>
    CopySummary SaveCopies(ResourceSource? source, string folder, string target, IProgress<int>? progress = null, CancellationToken cancellation = default);

    /// <summary>
    /// Czyta wszystkie pliki XDB i tworzy spis, który zna ich typy i powiązania. Działa długo, więc wołaj poza wątkiem okna.
    /// </summary>
    IResourceLibrary WithLinks(CancellationToken cancellation);

    /// <summary>
    /// Ten sam spis, w którym wybrane pliki czyta się z podanych wersji zamiast z wygrywających, także wtedy, gdy używa ich inny plik.
    /// Wyszukiwanie, typy i powiązania nadal opisują wersje, które wczyta gra.
    /// </summary>
    /// <param name="versions">Wersje według ścieżek. Wersja, której spis nie ma, jest pomijana.</param>
    IResourceLibrary WithVersions(IReadOnlyDictionary<string, ResourceVersion> versions);

    /// <summary>Czy ten spis zna powiązania. Bez nich dwie następne metody zwracają puste listy.</summary>
    bool HasLinks { get; }

    /// <summary>Pliki XDB, które odwołują się do tego pliku.</summary>
    IReadOnlyList<ResourceFile> GetUsers(ResourceFile file);

    /// <summary>Ścieżki, do których plik się odwołuje, choć gra ich nie ma.</summary>
    IReadOnlyList<string> GetMissing(ResourceFile file);
}

/// <param name="Source">Ten sam obiekt w tym wyglądzie. Służy tylko do czytania modelu i animacji, bo takiego obiektu nie ma w żadnym pliku.</param>
public sealed record ObjectVariant(string Name, ResourceObject Source)
{
    /// <summary>Tekst na liście wyboru.</summary>
    public override string ToString() => Name;
}

/// <summary>Co trafiło do moda.</summary>
/// <param name="Replaced">Pliki gry, które mod zastępuje. Zmiana dotyczy wszystkiego, co ich używa.</param>
/// <param name="Added">Nowe pliki, których używają tylko pliki zastąpione.</param>
/// <param name="NeededMods">Inne mody, z których pochodzą zmieniane pliki.</param>
public sealed record ModSummary(IReadOnlyList<string> Replaced, IReadOnlyList<string> Added, IReadOnlyList<string> NeededMods);

/// <param name="Folder">Nowy folder na dysku.</param>
/// <param name="Problems">Pliki, których nie zapisano, z przyczyną.</param>
public sealed record CopySummary(string Folder, int Saved, int Count, IReadOnlyList<string> Problems);

public enum ResourceSourceKind
{
    /// <summary>Archiwum PAK z katalogu data.</summary>
    Archive,

    /// <summary>Mod, mapa, kampania albo ustawienie pojedynku.</summary>
    Extra,

    /// <summary>Pliki leżące bezpośrednio w katalogu data.</summary>
    LooseFiles,
}

/// <param name="Path">Ścieżka archiwum albo katalogu na dysku.</param>
public sealed record ResourceSource(string Name, string Path, ResourceSourceKind Kind);

/// <param name="DosTime">Data zapisana jak w ZIP. Gra porównuje właśnie tę liczbę.</param>
/// <param name="Position">Położenie w archiwum. Dla plików luzem nie ma znaczenia.</param>
public sealed record ResourceVersion(ResourceSource Source, uint DosTime, long Size, long Position = 0)
{
    /// <summary>
    /// Zawartość pliku, którego nie ma na dysku, na przykład zmienionego w projekcie. Jest tutaj, żeby taki plik dało się przeczytać z każdego spisu.
    /// </summary>
    public byte[]? Content { get; init; }

    /// <summary>Data dla człowieka albo null, gdy zapis jest nieprawidłowy.</summary>
    public DateTime? Modified => ToDateTime(DosTime);

    public static DateTime? ToDateTime(uint dosTime)
    {
        var (date, time) = (dosTime >> 16, dosTime & 0xFFFF);
        var text = $"{1980 + (date >> 9)}-{date >> 5 & 15}-{date & 31} {time >> 11}:{time >> 5 & 63}:{(time & 31) * 2}";
        return DateTime.TryParseExact(text, "yyyy-M-d H:m:s", null, 0, out var modified) ? modified : null;
    }
}

/// <param name="Path">Ścieżka w grze, z ukośnikami /.</param>
/// <param name="Versions">Wersje od wygrywającej. Zawsze jest co najmniej jedna.</param>
public sealed record ResourceFile(string Path, ResourceKind Kind, IReadOnlyList<ResourceVersion> Versions)
{
    public string Name { get; } = System.IO.Path.GetFileName(Path);
    public string Folder { get; } = Path.Contains('/') ? Path[..Path.LastIndexOf('/')] : "";

    /// <summary>Rozszerzenie małymi literami, z kropką, albo pusty tekst.</summary>
    public string Extension { get; } = System.IO.Path.GetExtension(Path).ToLowerInvariant();

    /// <summary>Nazwa bez rozszerzenia i dopisanego typu, na przykład Fire z Fire.(Effect).xdb.</summary>
    public string ShortName => System.IO.Path.GetFileNameWithoutExtension(Name) is var name && name.IndexOf(".(", StringComparison.Ordinal) is > 0 and var end
        ? name[..end] : name;

    /// <summary>Typ głównego obiektu XDB, znany dopiero w spisie z powiązaniami. Dla pozostałych plików null.</summary>
    public string? ObjectType { get; init; }

    /// <summary>Wersja, którą wczyta gra.</summary>
    public ResourceVersion Winner => Versions[0];

    /// <summary>Wersja wybrana do podglądu zamiast wygrywającej albo null.</summary>
    public ResourceVersion? Chosen { get; init; }

    /// <summary>Wersja, którą czyta i pokazuje program.</summary>
    public ResourceVersion Shown => Chosen ?? Winner;
}

/// <summary>Rodzaj zasobu. Spis bez powiązań rozpoznaje go po nazwie, a z powiązaniami po typie obiektu w pliku XDB.</summary>
public enum ResourceKind
{
    Character,
    Model,
    Geometry,
    Texture,
    Material,
    Skeleton,
    Animation,
    Effect,
    Particles,
    Light,
    Sound,
    Interface,
    Text,
    Script,
    Data,
    Other,
}

public enum ResourceSize
{
    Small,
    Medium,
    Large,
}

public enum ResourceOrder
{
    Name,
    Kind,
    Source,
    Versions,
    Size,
}

/// <summary>Miejsce i filtry. Bez tekstu i filtrów wynikiem jest zawartość folderu, inaczej pliki także z podfolderów.</summary>
public sealed record ResourceQuery
{
    /// <summary>Pokazuje tylko pliki, które mają wersję w tym źródle.</summary>
    public ResourceSource? Source { get; init; }
    public string Folder { get; init; } = "";

    /// <summary>Szuka w całym źródle zamiast w folderze i podfolderach.</summary>
    public bool WholeSource { get; init; }

    /// <summary>Słowa oddzielone spacją. Każde musi być w ścieżce.</summary>
    public string Text { get; init; } = "";

    /// <summary>Słowa mogą być także w treści tekstów i skryptów. Pierwsze takie szukanie czyta je wszystkie.</summary>
    public bool InTexts { get; init; }
    public ResourceKind? Kind { get; init; }

    /// <summary>Typ obiektu XDB.</summary>
    public string? ObjectType { get; init; }
    public string? Extension { get; init; }

    /// <summary>Źródło wygrywającej wersji.</summary>
    public ResourceSource? Winner { get; init; }
    public ResourceSize? Size { get; init; }
    public bool ManyVersions { get; init; }

    /// <summary>Tylko pliki, które odwołują się do czegoś, czego gra nie ma.</summary>
    public bool MissingLinks { get; init; }

    public ResourceOrder Order { get; init; }
    public bool Descending { get; init; }

    public bool HasFilters => Kind is not null || ObjectType is not null || Extension is not null || Winner is not null || Size is not null
        || ManyVersions || MissingLinks;
    public bool IsSearch => HasFilters || !string.IsNullOrWhiteSpace(Text);

    public static ResourceSize SizeOf(long bytes) =>
        bytes < 10 * 1024 ? ResourceSize.Small : bytes < 300 * 1024 ? ResourceSize.Medium : ResourceSize.Large;
}

/// <summary>Wynik zapytania. Liczby przy filtrach mówią, ile plików zostanie po wybraniu danej wartości.</summary>
/// <param name="Folders">Podfoldery, tylko przy zwykłym przeglądaniu.</param>
/// <param name="SearchedCount">Liczba plików w przeszukanym miejscu, przed filtrami.</param>
public sealed record ResourceResult(
    IReadOnlyList<string> Folders,
    IReadOnlyList<ResourceFile> Files,
    int SearchedCount,
    IReadOnlyDictionary<ResourceKind, int> Kinds,
    IReadOnlyDictionary<string, int> ObjectTypes,
    IReadOnlyDictionary<string, int> Extensions,
    IReadOnlyDictionary<ResourceSource, int> Winners,
    IReadOnlyDictionary<ResourceSize, int> Sizes);
