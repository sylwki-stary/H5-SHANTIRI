using System.ComponentModel;

namespace Shantiri.Core;

/// <summary>Wspólny stan programu, który Host składa z modułów i przekazuje do GUI.</summary>
public sealed class CoreSession : INotifyPropertyChanged
{
    private readonly SettingsStore _store;
    private AppSettings _settings;

    public CoreSession(IEnumerable<IShantiriModule> modules, SettingsStore store)
    {
        Modules = [.. modules];
        var duplicate = Modules.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException($"Moduł dodany dwa razy: {duplicate.Key}", nameof(modules));

        _store = store;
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
        GameFolder = _settings.GameFolder is { } path ? GameFolder.Check(path) : null;
        if (GameFolder is { IsReady: true })
            Messages.Report("game");
        else
            Messages.Report("game", new Message(MessageSeverity.Error, GameFolder?.Problem ?? "Nie wskazano folderu gry.", ViewIds.Settings));
        PropertyChanged?.Invoke(this, new(nameof(GameFolder)));
    }

    private void ReportSettings(string text) =>
        Messages.Report("settings", new Message(MessageSeverity.Warning, text, ViewIds.Settings));
}
