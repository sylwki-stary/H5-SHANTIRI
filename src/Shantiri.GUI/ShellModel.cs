using System.ComponentModel;
using System.Windows;
using Shantiri.Core;

namespace Shantiri.GUI;

/// <summary>Widok, który potrafi pokazać wskazany plik gry.</summary>
public interface IResourceView
{
    void Show(string path);
}

/// <summary>Stan głównego okna: wybrany widok, pasek stanu i panel komunikatów.</summary>
public sealed class ShellModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private NavigationItem _current;

    public ShellModel(CoreSession session)
    {
        _session = session;
        Items = [.. ViewCatalog.All.Select(view => new NavigationItem(view, this))];
        _current = Items[0];
        session.PropertyChanged += (_, _) => Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<NavigationItem> Items { get; }
    public IEnumerable<NavigationItem> TopItems => Items.Where(item => !item.View.AtBottom);
    public IEnumerable<NavigationItem> BottomItems => Items.Where(item => item.View.AtBottom);

    public MessageLog Messages => _session.Messages;

    public NavigationItem Current
    {
        get => _current;
        set
        {
            if (_current == value)
                return;
            _current = value;
            Refresh();
        }
    }

    public bool IsGameMissing => Current.View.NeedsGame && _session.GameFolder is not { IsReady: true };

    /// <summary>Widok powstaje przy pierwszym otwarciu i zachowuje swój stan do końca pracy programu.</summary>
    public FrameworkElement? Content => IsGameMissing ? null : Current.GetContent(_session);

    public string GameProblem => _session.GameFolder?.Problem
        ?? "Program czyta zasoby z archiwów Heroes V. Wskaż folder, w którym jest katalog data. Pliki gry pozostaną bez zmian.";

    public string GameStatus => _session.GameFolder switch
    {
        null => "Gra: nie wskazano folderu",
        { IsReady: true } game => $"Gra: {game.Path}",
        var game => $"Gra: nie można użyć folderu {game.Path}",
    };

    public void Navigate(string viewId) => Current = Items.First(item => item.View.Id == viewId);

    /// <summary>Otwiera widok i pokazuje w nim plik gry.</summary>
    public void Show(string viewId, string path)
    {
        Navigate(viewId);
        if (Content is IResourceView view)
            view.Show(path);
    }

    private void Refresh()
    {
        foreach (var item in Items)
            item.Refresh();
        PropertyChanged?.Invoke(this, new(null)); // null: odczytaj wszystkie właściwości
    }
}

public sealed class NavigationItem(ViewDescriptor view, ShellModel shell) : INotifyPropertyChanged
{
    private FrameworkElement? _content;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewDescriptor View => view;

    public bool IsCurrent
    {
        get => shell.Current == this;
        set
        {
            if (value)
                shell.Current = this;
        }
    }

    internal FrameworkElement GetContent(CoreSession session)
    {
        if (_content is null)
        {
            _content = view.Create();
            _content.DataContext = session;
        }
        return _content;
    }

    internal void Refresh() => PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
}
