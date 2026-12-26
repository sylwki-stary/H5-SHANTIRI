using System.Numerics;

namespace Shantiri.Core;

/// <summary>
/// Tnie modele jednostek na części i składa z nich nowe wyglądy. Implementuje to moduł Assets. Każda metoda czyta pliki, więc wołaj ją poza
/// wątkiem okna. Gdy czegoś nie da się zrobić, przyczyna jest w treści <see cref="InvalidDataException"/>.
/// </summary>
public interface IModelDesigner
{
    /// <summary>Model, który pokazuje ten obiekt, na przykład postać, albo null, gdy nie da się go pociąć.</summary>
    ResourceFile? FindModel(IResourceLibrary library, ResourceFile file);

    /// <summary>Zestaw z cięciem zaproponowanym według kości.</summary>
    /// <param name="copy">Wersja z <see cref="FindCopy"/>, od której zaczyna zestaw, albo null, gdy od oryginału z gry.</param>
    ModelKit CreateKit(IResourceLibrary library, ResourceFile model, string name, ModelCopy? copy = null);

    /// <summary>Wersja tego modelu, którą zapisało w modzie SHANTIRI, albo null, gdy gra pokazuje oryginał. Cudzy mod liczy się jak gra.</summary>
    ModelCopy? FindCopy(IResourceLibrary library, ResourceFile model);

    /// <summary>Co można zrobić z modelem, który pokazuje ten plik, albo null, gdy plik nie pokazuje żadnego.</summary>
    KitUse? FindUse(IResourceLibrary library, ResourceFile file, IReadOnlyList<ModelKit> kits);

    /// <summary>
    /// Modele, których szkielet pasuje do szkieletu jednostki z zestawu, od najbardziej podobnego. Model zmieniony w modzie jest na liście dwa razy:
    /// jako oryginał i jako wersja z moda. Z samej jednostki jest tylko ta wersja, od której zestaw nie zaczyna. Czyta szkielety wszystkich modeli,
    /// więc trwa dłużej. Spis musi znać powiązania.
    /// </summary>
    IReadOnlyList<ModelRelative> FindRelatives(IResourceLibrary library, ModelKit kit, CancellationToken cancellation = default);

    /// <summary>Czyta plik .glb do biblioteki. Gra nie jest do tego potrzebna.</summary>
    LibraryAsset ReadAsset(string path);

    /// <summary>
    /// Jednostki z gry, których szkielet pasuje do szkieletu z pliku, od najbardziej podobnej. Za pierwszym razem czyta szkielety wszystkich modeli,
    /// więc trwa dłużej. Spis musi znać powiązania.
    /// </summary>
    LibraryUnits FindUnits(IResourceLibrary library, IReadOnlyList<LibraryBone> bones, CancellationToken cancellation = default);

    /// <summary>Otwiera zestaw do pracy.</summary>
    /// <param name="folder">Folder z plikami części.</param>
    IModelWorkshop Open(IResourceLibrary library, ModelKit kit, string folder);
}

/// <summary>Otwarty model jednej jednostki. Zestaw podaje się przy każdym wywołaniu, bo zmienia się podczas pracy.</summary>
public interface IModelWorkshop
{
    /// <summary>Plik modelu w grze.</summary>
    ResourceFile Model { get; }

    /// <summary>Model z gry bez żadnych zmian, także wtedy, gdy zestaw zaczyna od wersji z moda.</summary>
    ModelContent Original { get; }

    /// <summary>Wzór siatki, dla której jest ten warsztat. Zestaw z innym nie pasuje.</summary>
    string Shape { get; }

    /// <summary>Wysokość modelu z gry.</summary>
    float Height { get; }

    /// <summary>Nazwy kości szkieletu w kolejności z gry. Puste, gdy model go nie ma.</summary>
    IReadOnlyList<string> Bones { get; }

    /// <summary>Te same kości z miejscami w pozie z siatki.</summary>
    IReadOnlyList<ModelBone> Skeleton { get; }

    /// <summary>Podział na miejsca, który program proponuje według kości.</summary>
    (IReadOnlyList<KitSlot> Slots, byte[] Cut) Propose();

    /// <summary>Kości, które ruszają wskazanymi częściami.</summary>
    IReadOnlySet<string> FindBones(KitView view, Func<KitPiece, bool> isChosen);

    /// <summary>Części, które rusza ta kość, od tej, na którą działa najmocniej. Pomija te, które ledwo pociąga.</summary>
    IReadOnlyList<KitPiece> FindPieces(KitView view, string bone);

    /// <summary>Znacznik grupy z <see cref="KitGroup"/>, do której dodatek pasuje według kości i położenia.</summary>
    string GuessGroup(ModelKit kit, string part);

    /// <summary>Główne kolory części przed zmianą, od największego. Puste, gdy część nie ma tekstury.</summary>
    /// <param name="spot">Fragment części albo null, gdy chodzi o całą.</param>
    IReadOnlyList<PartColor> FindColors(ModelKit kit, string part, TextureSpot? spot = null);

    /// <summary>Większe fragmenty części, które można pomalować osobno, od największego. Puste, gdy tekstura nie dzieli się na nie wyraźnie.</summary>
    IReadOnlyList<PartFragment> FindFragments(ModelKit kit, string part);

    /// <summary>Miejsce tekstury na środku wskazanego trójkąta.</summary>
    /// <param name="number">Numer części w <see cref="KitView.Pieces"/>.</param>
    TextureSpot FindSpot(ModelKit kit, string part, KitView view, int number, int triangle);

    /// <summary>Który z fragmentów leży w tym miejscu tekstury, albo null.</summary>
    PartFragment? FindFragment(ModelKit kit, string part, IReadOnlyList<PartFragment> fragments, TextureSpot spot);

    /// <summary>Kawałek części w wskazanym miejscu.</summary>
    /// <param name="number">Numer części w <see cref="KitView.Pieces"/>.</param>
    /// <param name="brush">Wielkość pędzla, tak jak w <see cref="Paint"/>.</param>
    IReadOnlySet<int> FindPiece(ModelKit kit, string part, KitView view, int number, int triangle, PieceReach reach, float brush = 0);

    /// <summary>Co będzie, gdy te kawałki znikną z części.</summary>
    PartPiece CheckPiece(ModelKit kit, string part, IReadOnlySet<int> triangles);

    /// <summary>Usuwa kawałki z części. Reszta zostaje na swoim miejscu.</summary>
    ModelKit RemovePiece(ModelKit kit, string part, IReadOnlySet<int> triangles);

    /// <summary>Przywraca wszystko, co usunięto z części. Reszta zostaje na swoim miejscu.</summary>
    ModelKit RestorePieces(ModelKit kit, string part);

    /// <summary>Usuwa kawałki z części i robi z nich dodatek, który leży dokładnie tam, gdzie leżały.</summary>
    ModelKit DetachPiece(ModelKit kit, string part, IReadOnlySet<int> triangles, string name, out KitPart addition);

    /// <summary>Materiał części przed zmianą. Wszystkie pola mają wartość. Gdy część ma kilka materiałów, liczy się ten, który zajmuje najwięcej miejsca.</summary>
    KitFinish FindFinish(ModelKit kit, string part);

    /// <summary>Tekstury części, od tej, która zajmuje najwięcej miejsca.</summary>
    IReadOnlyList<PartTexture> FindTextures(ModelKit kit, string part);

    /// <summary>Tekstura części taka, jaką widać na modelu, w formacie PNG.</summary>
    byte[] WriteTexture(ModelKit kit, string part, string material);

    /// <summary>Czyta obraz z edytora i zamienia go na PNG, który przyjmie <see cref="ModelKitStore.AddTexture"/>.</summary>
    byte[] ReadTexture(byte[] file);

    /// <summary>Czyta obrazek do naklejenia i zamienia go na PNG, który przyjmie <see cref="ModelKitStore.AddTexture"/>. Proporcje zostają takie, jak w pliku.</summary>
    byte[] ReadPicture(byte[] file);

    /// <summary>Kładzie obrazek środkiem we wskazanym miejscu części.</summary>
    /// <param name="decal">Obrazek bez wielkości dostaje taką, która pasuje do części.</param>
    /// <param name="hit">Miejsce w <paramref name="view"/>, na jednym z fragmentów tej części.</param>
    KitDecal Stick(ModelKit kit, string part, KitDecal decal, KitView view, ModelHit hit);

    /// <summary>Maluje pędzlem po modelu. Wynik jest na razie tylko w pamięci, a do zestawu trafia po <see cref="EndBrush"/>.</summary>
    /// <param name="view">Podgląd, z którego jest <paramref name="hit"/>. Liczy się tylko na początku pociągnięcia.</param>
    /// <param name="isNew">Zaczyna nowe pociągnięcie. Bez tego pędzel jedzie dalej od ostatniego miejsca.</param>
    /// <returns>Ten sam podgląd z tym, co już namalowano.</returns>
    KitView Brush(ModelKit kit, string part, KitView view, ModelHit hit, KitBrush brush, bool isNew);

    /// <summary>Kończy pociągnięcie i zwraca obrazy PNG dla <see cref="KitPart.Paint"/>, po jednym na zmieniony materiał. Pusty oznacza, że gumka starła wszystko.</summary>
    IReadOnlyList<(string Material, byte[] Content)> EndBrush();

    /// <summary>Kształt z osią dopasowaną do części.</summary>
    /// <param name="axis">Kierunek osi albo null, gdy ma go wybrać program: długa część zmienia się wzdłuż siebie, a pozostałe od dołu do góry.</param>
    KitShape FindShape(ModelKit kit, string part, KitAxis? axis);

    /// <summary>Miejsca, których proporcje można zmienić.</summary>
    KitRegions Regions { get; }

    /// <summary>Kość, która rusza częścią najmocniej, albo null, gdy część nie ma kości.</summary>
    string? FindBone(ModelKit kit, string part);

    /// <summary>Kość, która najmocniej rusza wskazanym trójkątem, albo null, gdy trójkąt nie ma kości.</summary>
    /// <param name="part">Numer części w <see cref="KitView.Pieces"/>.</param>
    string? FindBone(KitView view, int part, int triangle);

    /// <summary>Model złożony z wybranych części.</summary>
    /// <param name="spread">Jak daleko rozsunąć części, od 0 do 1.</param>
    /// <param name="mark">Kawałki do wyróżnienia albo null.</param>
    KitView Show(ModelKit kit, KitLook look, float spread = 0, KitMark? mark = null);

    /// <summary>Oryginał z miejscami w różnych kolorach.</summary>
    /// <param name="colors">Kolory miejsc, od 0 do 1. Gdy jest ich mniej niż miejsc, powtarzają się.</param>
    KitView ShowCut(ModelKit kit, IReadOnlyList<Vector3> colors, float spread = 0);

    /// <summary>Sama część, na przykład na kafelek.</summary>
    /// <param name="slot">Miejsce albo null, gdy to dodatek.</param>
    /// <param name="part">Znacznik własnej części albo null, gdy chodzi o część z gry.</param>
    KitView ShowPart(ModelKit kit, string? slot, string? part);

    /// <summary>Przenosi do innego miejsca trójkąty wokół wskazanego.</summary>
    /// <param name="triangle">Numer trójkąta modelu.</param>
    /// <param name="brush">Wielkość pędzla: 0 to jeden trójkąt, a 1 to dziesiąta część wielkości modelu.</param>
    /// <returns>Nowa wartość <see cref="ModelKit.Cut"/>.</returns>
    byte[] Paint(ModelKit kit, int triangle, float brush, int slot);

    /// <summary>Zapisuje plik dla edytora grafiki: szkielet, część do przerobienia i reszta ciała jako wzór.</summary>
    /// <param name="slot">Miejsce, na które powstaje część, albo null, gdy to będzie dodatek.</param>
    /// <param name="path">Plik .glb. Istniejący zastępuje.</param>
    void Export(ModelKit kit, string? slot, string path);

    /// <summary>Czyta część z pliku .glb i sprawdza, czy pasuje do szkieletu i do krawędzi cięcia. Niczego nie zapisuje.</summary>
    /// <param name="slot">Miejsce, dla którego jest część, albo null, gdy to dodatek.</param>
    /// <param name="isPulled">Dociąga krawędź części do krawędzi cięcia.</param>
    PartCheck Check(ModelKit kit, string path, string? slot, bool isPulled);

    /// <summary>Miejsce, do którego krawędzi pasuje część z tego pliku, albo null, gdy wygląda na dodatek.</summary>
    string? GuessSlot(ModelKit kit, string path);

    /// <summary>Czy szkielet z pliku pasuje do tej jednostki, więc jego siatka może się z nią ruszać.</summary>
    bool IsFitting(IReadOnlyList<LibraryBone> bones);

    /// <summary>
    /// Robi części z pliku z biblioteki. Cały model z pasującym szkieletem dzieli na miejsca zestawu, a pojedyncza część trafia na swoje. Rzecz bez
    /// pasujących kości dostaje wielkość i miejsce według rodzaju, a broń i tarcza zastępują te, które jednostka trzyma. Niczego nie zapisuje.
    /// </summary>
    /// <param name="kind">Znacznik z <see cref="LibraryKind"/>.</param>
    /// <param name="limit">Najwięcej trójkątów w całym pliku. Gęstszy program upraszcza przed dopasowaniem, a sam plik zostaje bez zmian. Null oznacza, że bez granicy.</param>
    IReadOnlyList<LibraryPiece> TakeFile(ModelKit kit, string path, string name, string kind, int? limit = null, CancellationToken cancellation = default);

    /// <summary>
    /// Część ze wszystkimi zmianami: kolorami, malowaniem, kształtem, położeniem i usuniętymi kawałkami, gotowa do użycia przy innej jednostce. Bez
    /// przypiętych efektów, bo plik .glb ich nie zna. Niczego nie zapisuje.
    /// </summary>
    PartCopy Save(ModelKit kit, string part);

    /// <summary>Wygląd z częściami, których nie ma jeszcze w zestawie. Z kilku na to samo miejsce widać ostatnią. Niczego nie zapisuje.</summary>
    /// <param name="pieces">Części z <see cref="TakeFile"/> tego warsztatu.</param>
    KitView Try(ModelKit kit, KitLook look, IReadOnlyList<LibraryPiece> pieces);

    /// <summary>Sama część z pliku, na przykład na kafelek.</summary>
    KitView ShowPiece(LibraryPiece piece);

    /// <summary>
    /// Przenosi na nową wersję siatki wszystko, co zmieniono w części: położenie, kolory, malowanie, naklejki, efekty i usunięte kawałki. Obie wersje
    /// muszą mieć już pliki w folderze zestawu.
    /// </summary>
    /// <param name="next">Ta sama część z nowym plikiem i <see cref="KitPart.Source"/>.</param>
    PartRenewal Renew(ModelKit kit, KitPart next);

    /// <summary>Części, na które dzieli się model innej jednostki przy tym samym cięciu, już przeliczone na ten szkielet. Niczego nie zapisuje.</summary>
    /// <param name="model">Ścieżka modelu w grze.</param>
    /// <param name="copy">Wersja z moda, którą trzeba dopisać do zestawu razem z częścią, albo null, gdy to oryginał z gry.</param>
    IReadOnlyList<RelativePart> FindParts(ModelKit kit, string model, ModelCopy? copy = null);

    /// <summary>Przelicza na ten szkielet własną część z zestawu innej jednostki, razem z jej położeniem i ruchem. Niczego nie zapisuje.</summary>
    /// <param name="workshop">Otwarty zestaw tamtej jednostki.</param>
    PartCheck Take(ModelKit kit, IModelWorkshop workshop, ModelKit from, string part);

    /// <summary>Robi dodatek z całego modelu z gry, na przykład z broni albo przedmiotu z mapy, także gdy ma inny szkielet. Niczego nie zapisuje.</summary>
    PartCheck Take(ModelKit kit, ResourceFile model);

    /// <summary>Dosuwa część do ciała bez zmiany jej kształtu, aż się go dotknie.</summary>
    /// <returns>Nowa wartość <see cref="KitPart.Place"/>.</returns>
    KitPlace Snug(ModelKit kit, string part);

    /// <summary>
    /// Przenosi część do jej kości z <see cref="KitMotion.Bone"/>. Dodatek ląduje na ciele, którym ta kość rusza, a broń tym miejscem, którym trzymała
    /// się dotychczasowej kości.
    /// </summary>
    /// <returns>Nowa wartość <see cref="KitPart.Place"/>.</returns>
    KitPlace MoveToBone(ModelKit kit, string part);

    /// <summary>
    /// Opisy z mapy przygody i ikony wszystkich jednostek, które pokazują ten model w bitwie. Spis musi znać powiązania, a bez nich wynik jest pusty.
    /// </summary>
    KitUnits FindUnits();

    /// <summary>Animacje jednostki takie, jak w grze, bez zmian z wcześniejszych zapisów.</summary>
    IReadOnlyList<ModelAnimation> Animations { get; }

    /// <summary>Model ma animacje, które można zmienić. Bez nich nie ma też do czego przypiąć efektu.</summary>
    bool CanMove { get; }

    /// <summary>Animacja z efektami części, tempem i ruchem z tego wyglądu, taka sama jak po zapisie.</summary>
    /// <param name="animation">Jedna z <see cref="Animations"/>.</param>
    AnimationContent ShowMove(ModelKit kit, KitLook look, ModelAnimation animation);

    /// <summary>Dźwięk, który ma ta animacja w grze, albo null, gdy jest cicha.</summary>
    /// <param name="loan">Pożyczony ruch, który przynosi własny dźwięk, albo null.</param>
    KitSound? FindSound(ModelAnimation animation, KitLoan? loan);

    /// <summary>Sprawdza, czy to nagranie da się odczytać. Zepsute zgłasza jako <see cref="InvalidDataException"/>.</summary>
    void CheckRecording(byte[] file);

    /// <summary>Ruchy innego modelu, które można pożyczyć.</summary>
    /// <param name="model">Ścieżka modelu w grze.</param>
    IReadOnlyList<KitLoan> FindLoans(string model);

    /// <summary>Pliki innych obiektów, które mają te same animacje, co zmienione w tym wyglądzie. Spis musi znać powiązania.</summary>
    IReadOnlyList<string> FindSharers(ModelKit kit, KitLook look);

    /// <summary>Efekt dopasowany do wielkości i kształtu części. Długa część, na przykład miecz, dostaje go w kilku miejscach.</summary>
    /// <param name="effect">Plik z obiektem Effect.</param>
    KitEffect CreateEffect(ModelKit kit, string part, ResourceFile effect);

    /// <summary>Miejsce efektu części w tym wyglądzie albo null, gdy nie ma go gdzie położyć. Z kilku miejsc liczy się środkowe.</summary>
    KitEffectSpot? FindEffectSpot(ModelKit kit, KitLook look, string part, KitEffect effect);

    /// <summary>Co jest w efekcie z gry.</summary>
    KitEffectFacts CheckEffect(string file);

    /// <summary>Głowa z ramionami albo null, gdy szkielet nie ma kości głowy.</summary>
    /// <param name="pose">Poza, w której stoi model, albo null.</param>
    KitPortrait? FindPortrait(KitView view, ModelPose? pose);

    /// <summary>
    /// Składa pliki gry z wybranych części. Gdy zestaw tego chce, ten sam model dostaje też jednostka na mapie przygody. Zapisuje je
    /// <see cref="IModelExchange.Save"/>.
    /// </summary>
    /// <param name="drawIcon">Rysuje nową ikonę o podanym boku albo null, gdy zostaje ikona z gry.</param>
    ModelImport Compose(ModelKit kit, KitLook look, Func<int, TextureImage>? drawIcon = null);

    /// <summary>Uproszczona kopia, którą przy zapisie dostanie mapa przygody, albo null, gdy mapa jej nie dostanie. Trwa tyle co <see cref="Compose"/>.</summary>
    ModelContent? ShowOnMap(ModelKit kit, KitLook look);
}


/// <param name="Pieces">Skąd jest każda część modelu, w tej samej kolejności co <see cref="ModelContent.Parts"/>.</param>
public sealed record KitView(ModelContent Model, IReadOnlyList<KitPiece> Pieces)
{
    public int Triangles => Model.Parts.Sum(part => part.Mesh.Indices.Length / 3);

    /// <summary>Kości, z którymi poruszają się te części, od najważniejszej. Podaje je tylko <see cref="IModelWorkshop.ShowPart"/>.</summary>
    public IReadOnlyList<string> Bones { get; init; } = [];
}

/// <param name="Slot">Miejsce albo null, gdy to dodatek.</param>
/// <param name="Part">Znacznik własnej części albo null, gdy część jest z gry.</param>
/// <param name="Triangles">Numery trójkątów modelu z gry. Puste dla własnej części.</param>
public sealed record KitPiece(string? Slot, string? Part, int[] Triangles)
{
    /// <summary>Numery trójkątów w części, w kolejności z podglądu. W części z gry to te same numery co <see cref="Triangles"/>.</summary>
    public int[] Numbers { get; init; } = Triangles;

    /// <summary>Numer materiału części, zawsze taki sam mimo zmiany kolorów i tekstur.</summary>
    public int Material { get; init; }

    /// <summary>Środek obrotu własnej części, już po przesunięciu.</summary>
    public Vector3 Center { get; init; }

    /// <summary>Jak proporcje ciała zmieniają kierunki i długości przy własnej części. Ruch z <see cref="KitPart.Place"/> liczy się jeszcze przed nimi.</summary>
    public Matrix4x4 Stretch { get; init; } = Matrix4x4.Identity;
}

/// <summary>Wynik sprawdzenia części z edytora.</summary>
/// <param name="View">Oryginał z tą częścią na miejscu.</param>
/// <param name="Bones">Kości, z którymi się porusza.</param>
/// <param name="Textures">Tekstury razem z rozmiarem.</param>
/// <param name="EdgePoints">Ile punktów ma krawędź cięcia. Zero, gdy część żadnej nie ma.</param>
/// <param name="OpenPoints">Ile z nich nie ma odpowiednika w części, więc zostałaby tam szpara.</param>
public sealed record PartCheck(KitView View, string? Slot, int Triangles, IReadOnlyList<string> Bones, IReadOnlyList<string> Textures,
    int EdgePoints, int OpenPoints, IReadOnlyList<ImportNote> Notes)
{
    /// <summary>Część gotowa do zapisania w folderze zestawu.</summary>
    public required byte[] Content { get; init; }

    /// <summary>Grupa, do której pasuje dodatek, albo null, gdy część ma miejsce.</summary>
    public string? Group { get; init; }

    /// <summary>Szpara nie przeszkadza w dodaniu, bo część może też wchodzić pod sąsiednią albo na nią zachodzić.</summary>
    public bool CanAdd => Notes.All(note => !note.IsProblem);
}
