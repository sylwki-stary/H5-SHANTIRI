using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;

namespace Shantiri.Core;

/// <summary>Od najważniejszych. Dwa pierwsze rodzaje to braki programu, trzeci jest w samych plikach, a czwarty bywa zamierzony.</summary>
public enum GameCheckKind
{
    /// <summary>Program się pomylił: nieoczekiwany wyjątek, błąd rysowania albo obraz, na którym nic nie widać.</summary>
    Failure,

    /// <summary>Plik jest w grze, a program nie umie go odczytać. Plik może też być uszkodzony.</summary>
    Unread,

    /// <summary>Gra nie ma czegoś, co wskazuje ten plik.</summary>
    MissingInGame,

    /// <summary>Wszystko się wczytało, ale podgląd czegoś nie pokazuje tak, jak gra.</summary>
    Note,
}

/// <param name="Text">Opis po polsku, taki sam jak w oknie programu.</param>
/// <param name="Where">Wygląd albo animacja, której to dotyczy, albo pusty tekst.</param>
public sealed record GameCheckFinding(GameCheckKind Kind, ResourceFile File, string Text, string Where = "");

/// <summary>Ile plików jednego rodzaju program obejrzał.</summary>
/// <param name="Shown">Ile z nich program umie pokazać: odczytał ich treść, model, animację albo światło.</param>
public sealed record GameCheckType(string Name, int Count, int Shown);

/// <param name="Slowest">Pliki, które zajęły najwięcej czasu.</param>
public sealed record GameCheckResult(IReadOnlyList<GameCheckFinding> Findings, IReadOnlyList<GameCheckType> Types,
    IReadOnlyList<(ResourceFile File, TimeSpan Time)> Slowest, int Models, int Animations, int Pictures, int Exchanges);

public readonly record struct GameCheckProgress(int Done, int Count, int Findings);

/// <summary>Otwiera po kolei wszystkie pliki gry tak, jak robi to okno programu, i zbiera to, co się nie udało. Niczego w grze nie zmienia.</summary>
/// <param name="library">Spis z powiązaniami.</param>
/// <param name="renderer">Bez niego nic nie jest rysowane.</param>
/// <param name="animator">Bez niego animacje są tylko czytane.</param>
/// <param name="exchange">Bez niego nic nie jest eksportowane na próbę.</param>
public sealed class GameCheck(IResourceLibrary library, IModelRenderer? renderer, IAnimator? animator, IModelExchange? exchange = null)
{
    private const int Side = 64, LargeSide = 512, SlowestShown = 15;
    private const float FieldOfView = 35;
    private const string MapType = "AdvMapDesc";

    // Szkielet, siatka albo tekstura materiału leżą najwyżej tyle odwołań dalej.
    private const int MaxDepth = 3;

    private readonly ILookup<string, ResourceFile> _byName = library.Files.ToLookup(file => file.Name, StringComparer.OrdinalIgnoreCase);
    // Komunikat ma samą nazwę, a plik o tej samej nazwie bywa w innym folderze.
    private readonly HashSet<string> _missingNames = new(library.Files.SelectMany(library.GetMissing).Select(path => path[(path.LastIndexOf('/') + 1)..]), StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<GameCheckFinding> _findings = new();
    private readonly ConcurrentDictionary<string, bool> _animations = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _exchanged = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<(ResourceFile File, bool IsShown, TimeSpan Time)> _checked = new();

    // Karta pamięta tylko ostatni model, więc wszystkie obrazy jednego modelu powstają po kolei.
    private readonly Lock _drawing = new();
    private int _done, _models, _pictures, _exchanges;

    // Założenie: jeden plik potrzebuje do dwóch gigabajtów pamięci.
    private static int FindWorkers() => (int)Math.Clamp(CacheBudget.Memory / (2 * GraphicsCard.Gigabyte), 1, Environment.ProcessorCount);

    /// <summary>Działa długo, więc wołaj poza wątkiem okna.</summary>
    public GameCheckResult Run(IProgress<GameCheckProgress>? progress = null, CancellationToken cancellation = default)
    {
        // Mapa potrzebuje dużo pamięci, więc na końcu mapy idą pojedynczo.
        foreach (var group in library.Files.GroupBy(file => file.ObjectType == MapType).OrderBy(group => group.Key))
            Parallel.ForEach(Partitioner.Create(group, EnumerablePartitionerOptions.NoBuffering),
                new() { CancellationToken = cancellation, MaxDegreeOfParallelism = group.Key ? 1 : FindWorkers() }, file =>
                {
                    var start = Stopwatch.GetTimestamp();
                    var isShown = false;
                    Try(file, "", () => isShown = Check(file));
                    _checked.Enqueue((file, isShown, Stopwatch.GetElapsedTime(start)));
                    progress?.Report(new(Interlocked.Increment(ref _done), library.Files.Count, _findings.Count));
                });

        return new([.. _findings.Distinct().OrderBy(finding => finding.Kind).ThenBy(finding => finding.File.Path, StringComparer.OrdinalIgnoreCase)],
            [.. _checked.GroupBy(item => NameType(item.File)).Select(group => new GameCheckType(group.Key, group.Count(), group.Count(item => item.IsShown)))
                .OrderByDescending(type => type.Count - type.Shown).ThenBy(type => type.Name, StringComparer.OrdinalIgnoreCase)],
            [.. _checked.OrderByDescending(item => item.Time).Take(SlowestShown).Select(item => (item.File, item.Time))],
            _models, _animations.Count(animation => animation.Value), _pictures, _exchanges);
    }

    /// <summary>Typ obiektu XDB, katalog danych BIN albo rozszerzenie.</summary>
    private static string NameType(ResourceFile file) => file.ObjectType
        ?? (file.Extension.Length == 0 && file.Folder.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ? file.Folder.ToLowerInvariant()
            : file.Extension.Length > 0 ? file.Extension : "bez rozszerzenia");

    /// <returns>Czy program ma co pokazać.</returns>
    private bool Check(ResourceFile file)
    {
        foreach (var path in library.GetMissing(file))
            Add(GameCheckKind.MissingInGame, file, $"Gra nie ma wskazanego pliku: {path}");
        if (file.Extension != ".xdb")
            return library.ReadContent(file) is not null;

        var source = library.ReadObject(file);
        if (library.ReadSound(file, source) is not null)
            return true;
        if (source.Type == "AmbientLight")
        {
            foreach (var problem in library.ReadLight(file).Problem.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                Describe(file, "", problem);
            return true;
        }
        // Animacja nie ma własnego modelu. Rysuje ją obiekt, który jej używa, a tu wystarczy sam odczyt.
        if (source.Type is "AnimSet" or "BasicSkelAnim")
            return CheckAnimations(file, "", source, null);

        var isShown = CheckLook(file, "", source, false);
        if (source.Type is "Character" or "Model")
            Try(file, "wymiana", () => CheckExchange(file));
        foreach (var variant in library.FindVariants(source).Skip(1))
            Try(file, variant.Name, () => CheckLook(file, variant.Name, variant.Source, false));
        return isShown || library.FindTexture(source) is not null;
    }

    /// <summary>Model wyeksportowany dla edytora i od razu odczytany ma być taki sam jak w grze.</summary>
    private void CheckExchange(ResourceFile file)
    {
        if (exchange is null || !exchange.CanExchange(library, file) || exchange.FindLosses(library, file, path => _exchanged.TryAdd(path, true)) is not { } losses)
            return;
        Interlocked.Increment(ref _exchanges);
        foreach (var loss in losses)
            Add(GameCheckKind.Failure, file, $"Model po eksporcie i imporcie jest inny. {loss}", "wymiana");
    }

    private bool CheckLook(ResourceFile file, string where, ResourceObject source, bool underground)
    {
        if (library.ReadModel(file, source, underground) is not { } model)
            return false;
        Interlocked.Increment(ref _models);
        foreach (var problem in model.Problems)
            Describe(file, where, problem);
        Try(file, where, () => CheckPicture(file, where, model));
        Try(file, where, () => CheckAnimations(file, where, source, model));
        if (model.Scene is { HasTwoFloors: true } && !underground)
            Try(file, "podziemia", () => CheckLook(file, "podziemia", source, true));
        return true;
    }

    /// <summary>Każda animacja jest sprawdzana raz, na pierwszym modelu, który jej używa.</summary>
    private bool CheckAnimations(ResourceFile file, string where, ResourceObject source, ModelContent? model)
    {
        var animations = library.FindAnimations(file, source);
        foreach (var animation in animations)
        {
            // Animacja zapisana w środku obiektu nie ma własnej ścieżki.
            var key = $"{(animation.Field.Link is null ? $"{file.Path} {where}" : "")} {animation.Key} {animation.ObjectEffect?.Link?.Path}";
            // Odczyt bez modelu nie zastępuje sprawdzenia na modelu.
            if (!_animations.TryAdd(model is null ? $"{key}, sam odczyt" : key, model is not null))
                continue;
            var name = where.Length == 0 ? animation.Name : $"{where}, {animation.Name}";
            Try(file, name, () => CheckAnimation(file, name, animation, model));
        }
        return animations.Count > 0;
    }

    private void CheckAnimation(ResourceFile file, string where, ModelAnimation animation, ModelContent? model)
    {
        var content = library.ReadAnimation(animation);
        foreach (var problem in content.Problems)
            Describe(file, where, problem);
        if (model is null || animator is null)
            return;
        foreach (var problem in content.FindMismatch(model, animation))
            Add(GameCheckKind.Note, file, problem, where);

        var duration = content.Clip.Duration;
        var showsAnything = false;
        foreach (var time in new[] { duration / 2, 0, duration * 0.25f, duration * 0.75f, duration })
        {
            var pose = animator.GetPose(model, content, time);
            if (!IsFinite(pose))
            {
                Add(GameCheckKind.Failure, file, "Animacja daje położenia, które nie są liczbami.", where);
                return;
            }
            showsAnything |= pose.Sprites.Count + pose.Lights.Count + pose.Models.Count + pose.Trails.Count > 0;
            if (time == duration / 2)
                Draw(model, FindCamera(model, 0), pose);
        }
        if (animation.IsEffect && !showsAnything)
            Add(GameCheckKind.Note, file, "Efekt w żadnej ze sprawdzonych chwil nic nie pokazuje.", where);
    }

    private void CheckPicture(ResourceFile file, string where, ModelContent model)
    {
        // Pusta scena efektu nabiera treści dopiero w animacji.
        if (renderer is null || model is { Parts.Count: 0, Scene: null })
            return;
        // Obiekty, które się w scenie ruszają, dokłada dopiero animator.
        var pose = model.Scene is null ? null : animator?.GetPose(model, new(new("", 1, 0, [], [], []), 1, 0, []), 0);
        // Płaskiego albo jednostronnego modelu z jednej strony może nie być widać, a kamera sceny może patrzeć w puste miejsce.
        SceneCamera[] cameras = model.Scene is { Camera: var start }
            ? [.. Enumerable.Range(0, 4).Select(turn => start with { Yaw = start.Yaw + turn * 90 }),
                start with { Target = (model.Min + model.Max) / 2, Distance = Vector3.Distance(model.Min, model.Max), Pitch = -60 }]
            : [FindCamera(model, 0), FindCamera(model, 180), FindCamera(model, 0) with { Pitch = 60 }];
        var looks = cameras.Select(camera => Look(Draw(model, camera, pose)!)).ToArray();
        // Drobny wzór z progiem przezroczystości znika na małym obrazie, bo rysuje się wtedy z rozmytej tekstury.
        if (looks.All(look => look.IsEmpty))
            looks = [.. cameras.Select(camera => Look(Draw(model, camera, pose, LargeSide)!))];
        if (looks.All(look => look.IsEmpty))
            Add(InvisibleModel.Explain(model) is { } reason ? (GameCheckKind.Note, reason) : (GameCheckKind.Failure, model.Scene is null ? "Modelu nie widać w podglądzie." : "Obraz sceny jest pusty."));
        else if (looks.All(look => look.IsEmpty || look.IsBlack))
            Add((GameCheckKind.Failure, "Obraz jest cały czarny."));

        void Add((GameCheckKind Kind, string Text) found) => this.Add(found.Kind, file, found.Text, where);
    }

    private TextureImage? Draw(ModelContent model, SceneCamera camera, ModelPose? pose = null, int side = Side)
    {
        if (renderer is null)
            return null;
        lock (_drawing)
        {
            _pictures++;
            return renderer.Draw(model, new(model.Scene?.Light ?? SceneLight.Default, camera, side, side, new(0.5f), pose));
        }
    }

    private static SceneCamera FindCamera(ModelContent model, float yaw) => model.Scene?.Camera
        ?? new((model.Min + model.Max) / 2, Math.Max(Vector3.Distance(model.Min, model.Max) / 2, 0.001f) / MathF.Sin(FieldOfView * MathF.PI / 360), 30 + yaw, -20, FieldOfView);

    /// <summary>Tło jest w rogu obrazu. Kula wokół modelu do rogu nie sięga.</summary>
    private static (bool IsEmpty, bool IsBlack) Look(TextureImage picture)
    {
        const int near = 4, dark = 12;
        var (isEmpty, isBlack) = (true, true);
        for (var at = 0; at < picture.Pixels.Length; at += 4)
        {
            var (blue, green, red) = (picture.Pixels[at], picture.Pixels[at + 1], picture.Pixels[at + 2]);
            if (Math.Abs(blue - picture.Pixels[0]) + Math.Abs(green - picture.Pixels[1]) + Math.Abs(red - picture.Pixels[2]) <= near)
                continue;
            isEmpty = false;
            isBlack &= blue + green + red <= dark;
        }
        return (isEmpty, isBlack);
    }

    private static bool IsFinite(ModelPose pose) =>
        pose.Bones.All(IsFinite) && pose.Opacity.All(float.IsFinite)
        && pose.Sprites.All(sprite => float.IsFinite(sprite.Position.LengthSquared() + sprite.Size.LengthSquared()))
        && pose.Lights.All(light => float.IsFinite(light.Position.LengthSquared() + light.Radius)) && pose.Models.All(model => IsFinite(model.Pose));

    // Wyznacznik się nie nadaje. Model, który wyrasta z punktu, ma w odwrotnej macierzy skalę rzędu 1e12, a jej sześcian nie mieści się w liczbie.
    private static bool IsFinite(Matrix4x4 bone)
    {
        for (var at = 0; at < 16; at++)
            if (!float.IsFinite(bone[at / 4, at % 4]))
                return false;
        return true;
    }

    private void Try(ResourceFile file, string where, Action check)
    {
        try
        {
            check();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (IsGap(e.Message) || e.Message.StartsWith("Ten model jest pusty", StringComparison.Ordinal))
                Describe(file, where, e.Message);
            else
                Add(GameCheckKind.Unread, file, e.Message, where);
        }
        catch (RenderException e)
        {
            Add(GameCheckKind.Failure, file, $"Nie narysowano. {e.Message}", where);
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException))
        {
            // Pierwszy wiersz śladu mówi, gdzie w programie jest błąd.
            var place = e.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Shantiri.", StringComparison.Ordinal))?.Trim();
            Add(GameCheckKind.Failure, file, $"{e.GetType().Name}: {e.Message} {place}".TrimEnd(), where);
        }
    }

    /// <summary>Dzieli komunikaty modułów według początku zdania i tego, czy gra ma wymieniony w nich plik.</summary>
    private void Describe(ResourceFile file, string where, string problem)
    {
        var isRead = !problem.StartsWith("Nie odczytano", StringComparison.Ordinal) && !problem.StartsWith("Brakuje", StringComparison.Ordinal);
        var kind = IsGap(problem) ? GameCheckKind.MissingInGame
            : isRead ? GameCheckKind.Note
            : IsMissing(file, problem) ? GameCheckKind.MissingInGame : GameCheckKind.Unread;
        Add(kind, file, problem, where);
    }

    private static bool IsGap(string problem) =>
        problem.StartsWith("Gra nie ma", StringComparison.Ordinal) || problem.StartsWith("Ten plik XDB jest pusty", StringComparison.Ordinal);

    /// <summary>
    /// Czy przyczyną jest brak pliku w grze: samego wymienionego albo czegoś, co on wskazuje. Pomyłka niczego nie ukrywa,
    /// bo każdy uszkodzony plik z siatką, teksturą i ruchem jest też sprawdzany osobno.
    /// </summary>
    private bool IsMissing(ResourceFile file, string problem)
    {
        var words = problem.Split([' ', ',', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(word => word.TrimEnd('.', ',')).Where(word => word.EndsWith(".xdb", StringComparison.OrdinalIgnoreCase)).ToArray();
        return words.Length == 0 ? HasGap(file, MaxDepth) : words.All(word => !_byName[word].Any() || _missingNames.Contains(word) || _byName[word].Any(found => HasGap(found, MaxDepth)));
    }

    private bool HasGap(ResourceFile file, int depth)
    {
        if (library.GetMissing(file).Count > 0)
            return true;
        if (depth == 0 || file.Extension != ".xdb")
            return false;
        try
        {
            return FindFiles(library.ReadObject(file).Fields).Any(found => found != file && HasGap(found, depth - 1));
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            return false;
        }

        static IEnumerable<ResourceFile> FindFiles(IReadOnlyList<ResourceField> fields) =>
            fields.SelectMany(field => field.Link is { } link ? link.File is { } found ? [found] : [] : FindFiles(field.Object?.Fields ?? field.Fields));
    }

    private void Add(GameCheckKind kind, ResourceFile file, string text, string where = "") => _findings.Enqueue(new(kind, file, text, where));
}
