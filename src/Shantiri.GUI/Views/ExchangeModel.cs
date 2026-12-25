using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Zmiana na liście. Kliknięta pokazuje swoją część w podglądzie.</summary>
internal sealed record ChangeRow(string Icon, string Name, string Details, string? MeshName, bool IsProblem = false)
{
    public static ChangeRow Create(ModelChange change)
    {
        var state = (change.Kind, change.State) switch
        {
            (ModelChangeKind.Part or ModelChangeKind.Texture or ModelChangeKind.Animation, ModelChangeState.New) => "nowa",
            (_, ModelChangeState.New) => "nowy",
            (ModelChangeKind.Skeleton, _) => "z pliku",
            (_, ModelChangeState.Missing) => "nie ma w pliku",
            _ => "zmieniona",
        };
        return new(IconOf(change.Kind), change.Name, change.Details.Length == 0 ? state : $"{state}: {change.Details}", change.MeshName);
    }

    public static string IconOf(ModelChangeKind kind) => kind switch
    {
        ModelChangeKind.Texture => "IconTexture",
        ModelChangeKind.Skeleton => "IconSkeleton",
        ModelChangeKind.Animation => "IconAnimation",
        _ => "IconModel",
    };

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Details}";
}

/// <summary>Odpowiedź do wyboru przy pytaniu.</summary>
internal sealed class AnswerRow(string group, string text, bool isChosen, Action choose)
{
    public string Group => group;
    public string Text => text;

    public bool IsChosen
    {
        get => isChosen;
        set
        {
            if (value && !isChosen)
                choose();
        }
    }
}

internal sealed record QuestionRow(string Text, IReadOnlyList<AnswerRow> Answers, string? MeshName, bool IsOpen);

/// <summary>
/// Panel „Wymiana”: zapisuje model dla edytora grafiki, pilnuje tego pliku i po każdym jego zapisie pokazuje, co się zmieniło. Do moda trafia
/// to dopiero na polecenie.
/// </summary>
internal sealed class ExchangeModel : INotifyPropertyChanged
{
    private const int UsersShown = 6;

    private static readonly (ImportTarget Value, string Text)[] AllTargets =
    [
        (ImportTarget.Everywhere, "Zmień wszędzie, gdzie gra używa tych plików"),
        (ImportTarget.OnlyHere, "Zmień tylko ten obiekt"),
        (ImportTarget.NewObject, "Zrób nowy obiekt, a ten zostaw bez zmian"),
    ];

    private readonly CoreSession _session;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, int> _answers = [];
    private IResourceLibrary? _library;
    private ResourceFile? _file;
    private string? _path;
    private ModelImport? _import;
    private (DateTime Time, long Length) _read, _seen, _described;
    private int _step; // Zmienia się, gdy wynik trwającej pracy przestaje być potrzebny.
    private string _work = "", _problem = "", _result = "";
    private (IReadOnlyDictionary<string, byte[]> Files, ImportTarget Target, string Mod)? _saved;
    private bool _isSaved;
    private IReadOnlyList<string> _mods = []; // Mody, które zmieniają teraz ten model.
    private IResourceLibrary? _shown;

    public ExchangeModel(CoreSession session)
    {
        _session = session;
        _timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Watch(), Dispatcher.CurrentDispatcher) { IsEnabled = false };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Podgląd ma pokazać inny spis: <see cref="Shown"/>.</summary>
    public event Action? ShownChanged;

    /// <summary>Spis z modelem z edytora albo sprzed zmian. Null, gdy podgląd ma pokazać to, co jest w grze.</summary>
    public IResourceLibrary? Shown => _import is not { } import || !HasChanges ? null : ShowsOriginal ? import.Original : import.Library;

    /// <summary>Czy otwarty obiekt ma model, który da się wymieniać.</summary>
    public bool IsAvailable { get; private set; }

    /// <summary>Czy karta jest na ekranie. Ukryta nie pilnuje pliku, a po powrocie sprawdza go od razu.</summary>
    public bool IsActive
    {
        get;
        set
        {
            field = value;
            _timer.IsEnabled = value && _path is not null;
        }
    }

    public bool HasFile => _path is not null;
    public string FileName => _path is null ? "" : Path.GetFileName(_path);
    public string? FilePath => _path;
    public string ExportText => HasFile ? "Eksportuj jeszcze raz" : "Eksportuj model";
    public bool IsWorking => _work.Length > 0;
    public bool CanExport => !IsWorking && _library is { HasLinks: true };

    public bool HasChanges => _import is { Files.Count: > 0 } || _import is { Open: > 0 };

    /// <summary>Jedno zdanie o tym, co się teraz dzieje i co zrobić dalej.</summary>
    public string Status => IsWorking ? _work
        : _library is { HasLinks: false } ? "Trwa odczyt powiązań między plikami. Eksport będzie możliwy za chwilę."
        : !HasFile ? "Program zapisze jeden plik .glb z siatką, teksturami, szkieletem i animacjami. Otworzy go Blender i większość edytorów."
        : _problem.Length > 0 ? _problem
        : _import is not { } import ? $"Czekam na zapis pliku {FileName}."
        : import.Open > 0 ? $"Do rozstrzygnięcia: {import.Open:N0}. Podgląd pokazuje już model z pliku."
        : !HasChanges ? $"Czekam na zapis pliku {FileName}. Teraz jest w nim to samo, co w grze."
        : _isSaved || import.IsInGame ? "Zapisane w modzie. Gra wczyta ten model."
        : IsSetAside && ShowsOriginal ? $"Podgląd pokazuje oryginał, tak jak gra. Zmiany z pliku {FileName} obejrzysz pod „Po zmianach”."
        : "Gotowe do zapisania w modzie. Kolejny zapis w edytorze odświeży podgląd.";
    public bool IsProblem => !IsWorking && (_problem.Length > 0 || _import is { Open: > 0 });
    public bool IsReady => !IsWorking && !IsProblem && HasChanges;

    public IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    /// <summary>Ile rzeczy się nie zmieniło.</summary>
    public string SameText { get; private set; } = "";
    public IReadOnlyList<ChangeRow> Notes { get; private set; } = [];
    public bool HasNotes => Notes.Count > 0;
    public IReadOnlyList<QuestionRow> Questions { get; private set; } = [];

    /// <summary>Zaznaczona zmiana albo uwaga.</summary>
    public ChangeRow? SelectedChange
    {
        get;
        set
        {
            field = value;
            ChosenMesh = value?.MeshName;
            Refresh();
        }
    }

    /// <summary>Siatka, którą podgląd ma obrysować.</summary>
    public string? ChosenMesh { get; private set; }

    /// <summary>Podgląd pokazuje model sprzed zmian.</summary>
    public bool ShowsOriginal
    {
        get;
        set
        {
            if (value == field)
                return;
            field = value;
            Refresh();
            TellShown();
        }
    }

    public bool ShowsChanged
    {
        get => !ShowsOriginal;
        set => ShowsOriginal = !value;
    }

    /// <summary>Kogo dotyczy zapis.</summary>
    public IReadOnlyList<AnswerRow> Targets { get; private set; } = [];

    /// <summary>Null, dopóki użytkownik nie wybrał, a zmiana dotyczy też innych obiektów.</summary>
    private ImportTarget? Target
    {
        get;
        set
        {
            field = value;
            Targets = [.. AllTargets.Select(target => new AnswerRow("target", target.Text, target.Value == value, () => Target = target.Value))];
            CheckSaved();
            Refresh();
        }
    }

    public bool IsNewObject => Target == ImportTarget.NewObject;
    public string NewName { get; set { field = value; Refresh(); } } = "";

    /// <summary>Kto jeszcze zmieni się razem z tym obiektem.</summary>
    public string UsersText => _import is not { Users: { Count: > 0 } users } ? ""
        : $"Zmienianych plików używają też inne obiekty ({users.Count:N0}): {string.Join(", ", users.Take(UsersShown).Select(NameOf))}{(users.Count > UsersShown ? " i inne" : "")}.";

    public string ModName
    {
        get => _session.ModName;
        set
        {
            _session.ModName = value;
            CheckSaved();
            Refresh();
        }
    }

    /// <summary>Czy jest co zapisać albo cofnąć.</summary>
    public bool ShowsSaving => HasChanges || _mods.Count > 0;

    public bool CanSave => SaveHint.Length == 0;

    /// <summary>Dlaczego nie można teraz zapisać. Pusty tekst, gdy można.</summary>
    public string SaveHint => IsWorking ? "Chwila, program jeszcze pracuje."
        : _session.GameFolder is not { IsReady: true } game ? "Najpierw wskaż folder gry."
        : game.FindModPath(ModName) is null ? "Wpisz nazwę moda, która może być nazwą pliku."
        : _library is not { HasLinks: true } ? "Trwa odczyt powiązań między plikami. Zapis będzie możliwy za chwilę."
        : _import is { Open: > 0 } ? "Najpierw rozstrzygnij to, co jest zaznaczone wyżej."
        : _import is not { CanSave: true } ? "W pliku nie ma jeszcze zmian."
        : Target is null ? "Wybierz, których obiektów ma dotyczyć zmiana."
        : IsNewObject && NewName.Trim().Length == 0 ? "Podaj nazwę nowego obiektu."
        : "";

    /// <summary>To samo na panelu, o ile jest co zapisać.</summary>
    public string ShownHint => HasChanges && !IsWorking ? SaveHint : "";

    /// <summary>Czy któryś mod ma zapisany model tego obiektu.</summary>
    public bool CanRestore => _mods.Count > 0 && !IsWorking;

    public string RestoreHint => _mods.Count == 0 ? "Żaden mod zapisany w SHANTIRI nie zmienia tego modelu."
        : $"Usuwa zmiany tego modelu z: {string.Join(", ", _mods.Select(Path.GetFileName))}. Gra znów czyta oryginalne pliki, także w innych obiektach, które ich używają. "
            + "Pozostałe zmiany w modzie i plik z edytora zostają.";

    /// <summary>Wynik ostatniego eksportu, zapisu albo przywrócenia.</summary>
    public string Result => _result;

    /// <summary>Obiekt, który powstał przy ostatnim zapisie, o ile gra już go zna.</summary>
    public string? NewObject { get; private set; }
    public bool HasNewObject => NewObject is { } path && _session.Library?.GetFile(path) is not null;

    /// <summary>Od teraz panel dotyczy tego obiektu. Ten sam obiekt z nowego spisu zostaje przy swoim pliku i odpowiedziach.</summary>
    public async void Open(IResourceLibrary? library, ResourceFile? file)
    {
        var step = ++_step;
        var isSame = file is not null && file.Path == _file?.Path;
        (_library, _file, _import, _work, _problem) = (library, file, null, "", "");
        (_read, _seen) = (default, default);
        if (!isSame)
        {
            (_path, _result, NewObject, Target, NewName, IsAvailable, _saved, _mods) = (null, "", null, null, file?.ShortName ?? "", false, null, []);
            _answers.Clear();
            (ShowsOriginal, SelectedChange) = (false, null);
        }
        _timer.IsEnabled = false;
        ShowImport(tells: false); // Podgląd właśnie otwiera ten obiekt i sam zapyta o spis.
        if (_session.Exchange is not { } exchange || library is null || file is null)
            return;
        var known = _path;
        var (isAvailable, path) = await Task.Run(() => (exchange.CanExchange(library, file), known ?? FindExport(exchange, file)));
        if (step != _step)
            return;
        (IsAvailable, _path) = (isAvailable, isAvailable ? path : null);
        if (!isSame)
            ShowsOriginal = IsSetAside;
        FindSaved();
        _timer.IsEnabled = IsActive && _path is not null;
        Refresh();
        Watch();
    }

    /// <summary>Folder na modele. Nie w folderze gry, bo tam nikt nie szuka własnych prac.</summary>
    private static string ModelsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SHANTIRI", "Modele");

    /// <summary>Miejsce na model tego obiektu. Dwa obiekty mogą mieć tę samą nazwę, więc drugi dostaje numer.</summary>
    private static string FindPlace(IModelExchange exchange, ResourceFile file, out bool isUsed)
    {
        var name = string.Concat(file.ShortName.Split(Path.GetInvalidFileNameChars()));
        for (var number = 1; ; number++)
        {
            var full = number == 1 ? name : $"{name} {number}";
            var path = Path.Combine(ModelsFolder, full, $"{full}.glb");
            isUsed = exchange.IsExportOf(file, path);
            if (isUsed || !Directory.Exists(Path.GetDirectoryName(path)))
                return path;
        }
    }

    private static string? FindExport(IModelExchange exchange, ResourceFile file)
    {
        var path = FindPlace(exchange, file, out var isUsed);
        return isUsed && File.Exists(path) ? path : null;
    }

    public async void Export()
    {
        if (!CanExport || _session.Exchange is not { } exchange || _library is not { } library || _file is not { } file)
            return;
        var step = ++_step;
        (_work, _problem, _result) = ("Eksportowanie modelu…", "", "");
        Refresh();
        try
        {
            var (summary, kept) = await Task.Run(() =>
            {
                var path = FindPlace(exchange, file, out _);
                // Poprzedni plik może mieć zmiany, których jeszcze nie ma w modzie.
                var kept = KeepPrevious(path);
                var summary = exchange.Export(library, file, path);
                if (kept is not null && File.ReadAllBytes(kept).AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                {
                    DeleteWithNotes(kept);
                    kept = null;
                }
                return (summary, kept);
            });
            if (step != _step)
                return;
            _work = "";
            _answers.Clear();
            _path = summary.Path;
            _result = Describe(summary) + (kept is null ? "" : $"\nPoprzedni plik ze zmianami jest teraz pod nazwą {Path.GetFileName(kept)}.");
            _timer.IsEnabled = IsActive;
            (_read, _described) = (default, default);
            Refresh();
            OpenFolder();
            Watch();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (step != _step)
                return;
            (_work, _result) = ("", $"Nie wyeksportowano modelu. {e.Message}");
            Refresh();
        }
    }

    private static string? KeepPrevious(string path)
    {
        if (!File.Exists(path))
            return null;
        var kept = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} {File.GetLastWriteTime(path):yyyy-MM-dd HH-mm-ss}.glb");
        File.Copy(path, kept, overwrite: true);
        if (File.Exists(NotesOf(path)))
            File.Copy(NotesOf(path), NotesOf(kept), overwrite: true);
        return kept;
    }

    private static void DeleteWithNotes(string path)
    {
        File.Delete(path);
        File.Delete(NotesOf(path));
    }

    private static string NotesOf(string path) => Path.ChangeExtension(path, ".shantiri");

    private static string Describe(ExportSummary summary)
    {
        string[] parts =
        [
            ResourceText.Count(summary.Parts, "część siatki", "części siatki", "części siatki"),
            .. summary.Textures == 0 ? [] : (string[])[ResourceText.Count(summary.Textures, "tekstura", "tekstury", "tekstur")],
            .. summary.Bones == 0 ? [] : (string[])[ResourceText.Count(summary.Bones, "kość", "kości", "kości")],
            .. summary.Animations == 0 ? [] : (string[])[ResourceText.Count(summary.Animations, "animacja", "animacje", "animacji")],
        ];
        return $"W pliku jest {string.Join(", ", parts)}. Po zmianach zapisz go w edytorze pod tą samą nazwą."
            + string.Concat(summary.Notes.Select(note => $"\n{note}"));
    }

    /// <summary>Używa pliku wskazanego przez użytkownika zamiast własnego eksportu.</summary>
    public void Use(string path)
    {
        if (!IsAvailable || IsWorking)
            return;
        if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
        {
            _result = $"Program czyta pliki .glb, a to jest {Path.GetExtension(path)}. W Blenderze zapisz go przez File, Export, glTF 2.0 (.glb).";
            Refresh();
            return;
        }
        (_path, _read, _seen, _described, _result, _problem) = (path, default, default, default, "", "");
        TakeBack();
        _answers.Clear();
        _timer.IsEnabled = IsActive;
        Watch();
    }

    /// <summary>Sprawdza, czy edytor zapisał plik. Czyta go dopiero wtedy, gdy przez sekundę nic się w nim nie zmieniło.</summary>
    private void Watch()
    {
        // Bez powiązań nie wiadomo, kto jeszcze używa zmienianych plików.
        if (_path is not { } path || IsWorking || _library is not { HasLinks: true })
            return;
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            if (_problem.Length > 0 && _import is null)
                return;
            (_import, _problem, _read) = (null, $"Nie ma już pliku {FileName}. Wyeksportuj model jeszcze raz albo przywróć plik.", default);
            ShowImport();
            return;
        }
        var stamp = (file.LastWriteTimeUtc, file.Length);
        if (stamp == _read)
            return;
        var isStable = stamp == _seen || DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromSeconds(2);
        _seen = stamp;
        if (isStable)
            Read();
    }

    private async void Read()
    {
        if (_session.Exchange is not { } exchange || _library is not { } library || _file is not { } file || _path is not { } path)
            return;
        var step = ++_step;
        _read = _seen;
        if (_session.Workspace.SetAside.ContainsKey(path) && !IsSetAside)
            TakeBack(); // Edytor zapisał plik jeszcze raz, więc użytkownik do niego wrócił.
        _work = $"Czytanie pliku {FileName}…";
        Refresh();
        ModelImport? import = null;
        var problem = "";
        try
        {
            var answers = new Dictionary<string, int>(_answers);
            import = await Task.Run(() => exchange.Import(library, file, path, answers));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = $"Nie da się użyć pliku {FileName}. {e.Message}";
        }
        if (step != _step)
            return;
        (_import, _problem, _work) = (import, problem, "");
        if (_described != default && _described != _read)
            _result = ""; // Opis eksportu albo zapisu do moda nie dotyczy już tego, co jest w pliku.
        _described = _read;
        // Gdy nikt inny nie używa tych plików, nie ma o co pytać.
        if (import is { Users.Count: 0 })
            Target ??= ImportTarget.Everywhere;
        ShowImport();
    }

    private void ShowImport(bool tells = true)
    {
        CheckSaved();
        var changes = _import?.Changes ?? [];
        Changes = [.. changes.Where(change => change.State != ModelChangeState.Same).Select(ChangeRow.Create)];
        var same = changes.Where(change => change.State == ModelChangeState.Same).CountBy(change => change.Kind).ToDictionary();
        SameText = same.Count == 0 ? "" : "Bez zmian: " + string.Join(", ", same.Select(kind => kind.Key switch
        {
            ModelChangeKind.Part => ResourceText.Count(kind.Value, "część", "części", "części"),
            ModelChangeKind.Texture => ResourceText.Count(kind.Value, "tekstura", "tekstury", "tekstur"),
            ModelChangeKind.Animation => ResourceText.Count(kind.Value, "animacja", "animacje", "animacji"),
            _ => "szkielet",
        }));
        Notes = [.. _import?.Notes.OrderByDescending(note => note.IsProblem).Select(note => new ChangeRow("", note.Text, "", note.MeshName, note.IsProblem)) ?? []];
        Questions = [.. _import?.Questions.Select(question => new QuestionRow(question.Text,
            [.. question.Options.Select((text, number) => new AnswerRow(question.Id, text, question.Answer == number, () => Answer(question.Id, number)))],
            question.MeshName, question.Answer is null)) ?? []];
        Refresh();
        TellShown(tells);
    }

    private void TellShown(bool tells = true)
    {
        var changed = _shown != Shown;
        _shown = Shown;
        if (changed && tells)
            ShownChanged?.Invoke();
    }

    /// <summary>Sprawdza, czy to, co jest w pliku, trafiło już do moda z tymi samymi ustawieniami.</summary>
    private void CheckSaved() => _isSaved = _saved is { } saved && _import is { } import && Target == saved.Target && ModName == saved.Mod
        && saved.Files.Count == import.Files.Count && import.Files.All(changed => saved.Files.TryGetValue(changed.Key, out var content) && content.AsSpan().SequenceEqual(changed.Value));

    private void Answer(string question, int number)
    {
        _answers[question] = number;
        if (!IsWorking)
            Read();
    }

    public async void Save()
    {
        if (!CanSave || _session.Exchange is not { } exchange || _import is not { } import || Target is not { } target)
            return;
        var step = ++_step;
        var mod = _session.GameFolder!.FindModPath(ModName)!;
        (_work, _result) = ("Zapisywanie moda…", "");
        Refresh();
        try
        {
            var summary = await Task.Run(() => exchange.Save(import, mod, target, NewName));
            _result = $"Zapisano w UserMODs/{Path.GetFileName(mod)}: {ResourceText.Files(summary.Files.Count)}. Program odczytał je z powrotem i są takie, jak w podglądzie.";
            if (target == ImportTarget.NewObject)
                (NewObject, _result) = (summary.Path, $"{_result}\nNowy obiekt: {summary.Path}. W grze pokaże go dopiero stworzenie albo obiekt mapy, który go wskaże.");
            (_saved, _work) = ((import.Files, target, ModName), "");
            CheckSaved();
            TakeBack();
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_work, _result) = ("", $"Nie zapisano moda. {e.Message}");
        }
        if (step == _step)
            Refresh();
    }

    /// <summary>Usuwa z modów zmiany tego modelu i pokazuje oryginał. Plik z edytora zostaje, więc można je zapisać jeszcze raz.</summary>
    public async void Restore()
    {
        if (!CanRestore || _session.Exchange is not { } exchange || _session.Library is not { } library || _file is not { } file)
            return;
        (_work, _result) = ("Przywracanie oryginału…", "");
        Refresh();
        try
        {
            var summary = await Task.Run(() => exchange.Restore(library, file));
            _result = $"Cofnięto {ResourceText.Files(summary.Files.Count)} w: {string.Join(", ", summary.Mods.Select(Path.GetFileName))}. "
                + (summary.Others.Count == 0 ? "Ten model ma znów wygląd z oryginalnych plików gry."
                    : $"Ten model zmieniają jeszcze: {string.Join(", ", summary.Others)}. Tych zmian nie zapisał model z edytora, więc zostały.")
                + (HasFile ? " Plik z edytora został na dysku." : "");
            (_work, _saved, _mods) = ("", null, []);
            SetAside();
            CheckSaved();
            _session.RefreshGameFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_work, _result) = ("", $"Nie przywrócono oryginału. {e.Message}");
        }
        Refresh();
    }

    private async void FindSaved()
    {
        if (_session.Exchange is not { } exchange || _library is not { } library || _file is not { } file)
            return;
        var mods = await Task.Run(() => exchange.FindSaved(library, file));
        if (_library != library || _file != file)
            return;
        _mods = mods;
        Refresh();
    }

    /// <summary>Czy użytkownik przywrócił oryginał, a plik z edytora od tego czasu się nie zmienił.</summary>
    private bool IsSetAside => _path is { } path && _session.Workspace.SetAside.TryGetValue(path, out var time) && File.GetLastWriteTimeUtc(path) == time;

    private void SetAside()
    {
        if (_path is { } path && File.Exists(path))
            _session.Workspace = _session.Workspace with { SetAside = new Dictionary<string, DateTime>(_session.Workspace.SetAside) { [path] = File.GetLastWriteTimeUtc(path) } };
        ShowsOriginal = true;
    }

    /// <summary>Podgląd znów pokazuje model z pliku.</summary>
    private void TakeBack()
    {
        if (_path is { } path && _session.Workspace.SetAside.ContainsKey(path))
            _session.Workspace = _session.Workspace with { SetAside = _session.Workspace.SetAside.Where(file => file.Key != path).ToDictionary() };
        ShowsOriginal = false;
    }

    public void OpenFolder()
    {
        if (_path is not { } path)
            return;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path)}\"") { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            _result = $"Nie otwarto folderu. Plik jest tutaj: {path}";
            Refresh();
        }
    }

    private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    private void Refresh() => PropertyChanged?.Invoke(this, new(null));
}
