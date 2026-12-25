namespace Shantiri.Core;

/// <summary>
/// Wymienia modele z edytorami grafiki przez pliki .glb. Implementuje to moduł Assets. Każda metoda czyta albo zapisuje pliki, więc wołaj ją
/// poza wątkiem okna.
/// </summary>
public interface IModelExchange
{
    /// <summary>Czy ten obiekt ma własny model, który da się wymieniać.</summary>
    bool CanExchange(IResourceLibrary library, ResourceFile file);

    /// <summary>Zapisuje model z teksturami, szkieletem i animacjami, a obok zapiski, po których program pozna zmiany.</summary>
    /// <param name="library">Spis z powiązaniami, bo model bierze animacje od postaci, które go używają.</param>
    /// <param name="path">Plik .glb. Istniejący zastępuje.</param>
    /// <exception cref="InvalidDataException">Obiekt nie ma modelu, który da się wymieniać.</exception>
    ExportSummary Export(IResourceLibrary library, ResourceFile file, string path);

    /// <summary>Czy ten plik .glb powstał z tego obiektu.</summary>
    bool IsExportOf(ResourceFile file, string path);

    /// <summary>Czyta plik .glb i porównuje go z modelem z gry. Niczego nie zapisuje.</summary>
    /// <param name="file">Obiekt, który ma dostać ten model.</param>
    /// <param name="answers">Odpowiedzi na pytania z poprzedniego odczytu, według <see cref="ImportQuestion.Id"/>.</param>
    /// <exception cref="InvalidDataException">Pliku nie da się odczytać albo model nie nadaje się do gry. Powód jest w treści.</exception>
    ModelImport Import(IResourceLibrary library, ResourceFile file, string path, IReadOnlyDictionary<string, int> answers);

    /// <summary>Zapisuje zmieniony model w modzie, a potem czyta go z powrotem i porównuje.</summary>
    /// <param name="modPath">Plik moda na dysku.</param>
    /// <param name="name">Nazwa nowego obiektu, gdy <paramref name="target"/> to <see cref="ImportTarget.NewObject"/>.</param>
    /// <exception cref="InvalidDataException">Nie da się złożyć działającego moda. Powód jest w treści, a plik moda się nie zmienia.</exception>
    ImportSummary Save(ModelImport import, string modPath, ImportTarget target, string name = "");

    /// <summary>Eksportuje model, od razu czyta go z powrotem i porównuje, bez zapisywania na dysku. Model bez poprawek ma wrócić taki sam.</summary>
    /// <param name="isNew">Czy tej siatki albo animacji jeszcze nie sprawdzano. Używa ich wiele obiektów, a wystarczy raz.</param>
    /// <returns>Różnice, czyli błędy programu, albo null, gdy wszystko było już sprawdzone.</returns>
    /// <exception cref="InvalidDataException">Obiekt nie ma modelu, który da się wymieniać.</exception>
    IReadOnlyList<string>? FindLosses(IResourceLibrary library, ResourceFile file, Func<string, bool> isNew);

    /// <summary>Mody z SHANTIRI, w których model z edytora zmienia pliki tego obiektu. Szuka we wszystkich, także gdy zapisano go z innego obiektu.</summary>
    /// <returns>Ścieżki modów na dysku.</returns>
    IReadOnlyList<string> FindSaved(IResourceLibrary library, ResourceFile file);

    /// <summary>Usuwa z modów to, co modele z edytora zmieniły w plikach tego obiektu, więc gra znów czyta oryginalne pliki. Inne zmiany zostają.</summary>
    RestoreSummary Restore(IResourceLibrary library, ResourceFile file);
}

/// <param name="Files">Pliki, które zniknęły z modów albo wróciły do wcześniejszej postaci.</param>
/// <param name="Mods">Zmienione mody.</param>
/// <param name="Others">Mody i mapy, które nadal zmieniają pliki tego obiektu, a nie zrobił tego model z edytora.</param>
public sealed record RestoreSummary(IReadOnlyList<string> Files, IReadOnlyList<string> Mods, IReadOnlyList<string> Others);

/// <param name="Path">Zapisany plik .glb.</param>
/// <param name="Notes">Czego edytor nie pokaże tak, jak gra.</param>
public sealed record ExportSummary(string Path, int Parts, int Textures, int Bones, int Animations, IReadOnlyList<string> Notes);

/// <summary>Model z edytora przygotowany dla gry.</summary>
/// <param name="File">Obiekt, który dostaje model.</param>
/// <param name="Library">Spis plików gry, w którym zmienione pliki są już podmienione. Podgląd z tego spisu pokazuje to, co wczyta gra.</param>
/// <param name="Changes">Wszystkie części, tekstury i animacje, także te bez zmian.</param>
/// <param name="Users">Inne obiekty, które używają zmienionych plików.</param>
public sealed record ModelImport(ResourceFile File, IResourceLibrary Library, IReadOnlyList<ModelChange> Changes, IReadOnlyList<ImportNote> Notes,
    IReadOnlyList<ImportQuestion> Questions, IReadOnlyList<string> Users)
{
    /// <summary>Spis bez zmian z edytora.</summary>
    public required IResourceLibrary Game { get; init; }

    /// <summary>Zmienione i nowe pliki według ścieżki w grze.</summary>
    public required IReadOnlyDictionary<string, byte[]> Files { get; init; }

    /// <summary>Pliki modelu sprzed zmian. Z nich powstaje kopia dla jednego obiektu.</summary>
    public required IReadOnlyDictionary<string, byte[]> OriginalFiles { get; init; }

    /// <summary>Spis z oryginalnym modelem, czyli bez niczego, co zapisały w modach modele z edytora.</summary>
    public required IResourceLibrary Original { get; init; }

    /// <summary>Gra już ma wszystkie te zmiany.</summary>
    public bool IsInGame { get; init; }

    /// <summary>Ile rzeczy trzeba jeszcze poprawić albo rozstrzygnąć.</summary>
    public int Open => Notes.Count(note => note.IsProblem) + Questions.Count(question => question.Answer is null);

    public bool CanSave => Open == 0 && Files.Count > 0;
}

public enum ModelChangeKind
{
    Part,
    Texture,
    Skeleton,
    Animation,
}

public enum ModelChangeState
{
    Same,
    Changed,
    New,

    /// <summary>Jest w grze, a w pliku z edytora nie.</summary>
    Missing,
}

/// <param name="Details">Co się zmieniło, na przykład liczba trójkątów. Puste, gdy nic.</param>
/// <param name="MeshName">Nazwa siatki, na której widać tę zmianę, albo null.</param>
public sealed record ModelChange(ModelChangeKind Kind, string Name, ModelChangeState State, string Details, string? MeshName = null);

/// <param name="IsProblem">Bez poprawki nie da się zapisać modelu. W przeciwnym razie program poradził sobie sam.</param>
public sealed record ImportNote(string Text, bool IsProblem, string? MeshName = null);

/// <param name="Answer">Wybrana odpowiedź albo null, gdy trzeba ją dopiero wskazać.</param>
public sealed record ImportQuestion(string Id, string Text, IReadOnlyList<string> Options, int? Answer, string? MeshName = null);

public enum ImportTarget
{
    /// <summary>Zmienia pliki pod ich ścieżkami, więc nowy model mają wszystkie obiekty, które ich używają.</summary>
    Everywhere,

    /// <summary>Zmienione pliki dostają kopie, których używa tylko ten obiekt.</summary>
    OnlyHere,

    /// <summary>Obiekt też dostaje kopię, a ten z gry zostaje bez zmian.</summary>
    NewObject,
}

/// <param name="Path">Ścieżka obiektu w grze, który ma teraz nowy model.</param>
/// <param name="Files">Wszystkie pliki zapisane w modzie dla tego modelu.</param>
public sealed record ImportSummary(string Path, IReadOnlyList<string> Files);
