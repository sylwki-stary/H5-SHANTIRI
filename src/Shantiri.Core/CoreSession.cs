using System.ComponentModel;

namespace Shantiri.Core;

/// <summary>Wspólny stan programu, który Host składa z modułów i przekazuje do GUI.</summary>
public sealed class CoreSession : INotifyPropertyChanged
{
    private readonly SettingsStore _store;
    private readonly IResourceReader? _reader;
    private AppSettings _settings;
    private CancellationTokenSource _loading = new();

    public CoreSession(IEnumerable<IShantiriModule> modules, SettingsStore store, IResourceReader? reader = null)
    {
        Modules = [.. modules];
        var duplicate = Modules.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException($"Moduł dodany dwa razy: {duplicate.Key}", nameof(modules));

        _store = store;
        _reader = reader;
        _settings = store.Load(out var error);
        if (error is not null)
            ReportSettings($"Nie odczytano ustawień, użyto domyślnych. {error}");
        ApplyGameFolder();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<IShantiriModule> Modules { get; }

    public MessageLog Messages { get; } = new();

    /// <summary>Wskazany folder gry, także nieprawidłowy, albo null, gdy użytkownik żadnego nie wskazał.</summary>
    public GameFolder? GameFolder { get; private set; }

    /// <summary>Spis plików gry albo null, gdy nie ma folderu lub trwa pierwszy odczyt.</summary>
    public IResourceLibrary? Library { get; private set; }

    public bool IsLibraryLoading { get; private set; }

    /// <summary>Trwający albo zakończony odczyt spisu. Nie zgłasza wyjątków: problemy trafiają do <see cref="Messages"/>.</summary>
    public Task LibraryLoading { get; private set; } = Task.CompletedTask;

    public void SetGameFolder(string? path)
    {
        _settings = _settings with { GameFolder = path };
        if (_store.Save(_settings) is { } error)
            ReportSettings($"Nie zapisano ustawień. {error}");
        else
            Messages.Report("settings");
        ApplyGameFolder();
    }

    /// <summary>Sprawdza folder jeszcze raz, na przykład po dodaniu moda do gry.</summary>
    public void RefreshGameFolder() => ApplyGameFolder();

    private void ApplyGameFolder()
    {
        var previous = GameFolder?.Path;
        GameFolder = _settings.GameFolder is { } path ? GameFolder.Check(path) : null;
        if (GameFolder is { IsReady: true })
            Messages.Report("game");
        else
            Messages.Report("game", new Message(MessageSeverity.Error, GameFolder?.Problem ?? "Nie wskazano folderu gry.", ViewIds.Settings));

        // Przy odświeżaniu tego samego folderu stary spis zostaje, aż powstanie nowy.
        if (GameFolder is not { IsReady: true } || GameFolder.Path != previous)
            Library = null;
        _loading.Cancel();
        _loading = new();
        LibraryLoading = LoadLibraryAsync(GameFolder, _loading.Token);
        PropertyChanged?.Invoke(this, new(null)); // null: zmieniło się kilka właściwości
    }

    private async Task LoadLibraryAsync(GameFolder? game, CancellationToken cancellation)
    {
        if (_reader is null || game is not { IsReady: true })
        {
            IsLibraryLoading = false;
            Messages.Report("library");
            return;
        }

        IsLibraryLoading = true;
        IResourceLibrary? library = null;
        string[] problems;
        try
        {
            library = await Task.Run(() => _reader.Load(game, cancellation), cancellation);
            problems = [.. library.Problems];
        }
        catch (Exception e)
        {
            problems = [$"Nie odczytano plików gry. {e.Message}"];
        }

        // Nowszy odczyt zastąpił ten.
        if (cancellation.IsCancellationRequested)
            return;
        IsLibraryLoading = false;
        Library = library;
        Messages.Report("library", [.. problems.Select(text => new Message(MessageSeverity.Warning, text, ViewIds.Settings))]);
        PropertyChanged?.Invoke(this, new(null));
    }

    private void ReportSettings(string text) =>
        Messages.Report("settings", new Message(MessageSeverity.Warning, text, ViewIds.Settings));
}
