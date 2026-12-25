using System.ComponentModel;
using System.Windows;
using Shantiri.Core;
using Shantiri.GUI.Views;

namespace Shantiri.GUI;

/// <summary>Widok, który potrafi pokazać wskazany plik gry.</summary>
public interface IResourceView
{
    void Show(string path);
}

/// <summary>Widok, w którym można być w różnych miejscach. „Wstecz” i „Naprzód” wracają do nich, a nie tylko do samego widoku.</summary>
public interface IPlaceView
{
    /// <summary>Zaraz zmieni się miejsce, więc to ostatnia chwila na odczytanie dotychczasowego.</summary>
    event Action? Leaving;

    /// <summary>Miejsce się zmieniło.</summary>
    event Action? Moved;

    object? Place { get; }

    void Restore(object place);
}

/// <summary>Widok, który ma co zapamiętać do następnego uruchomienia programu.</summary>
public interface IStateView
{
    void Save();
}

/// <summary>Miejsce w programie.</summary>
/// <param name="Place">Miejsce wewnątrz widoku albo null.</param>
public sealed record ShellPlace(string ViewId, object? Place);

/// <summary>Stan głównego okna: wybrany widok, historia, pasek stanu i panel komunikatów.</summary>
public sealed class ShellModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private readonly VisitHistory<ShellPlace> _history;
    private NavigationItem _current;
    private string? _gamePath;
    private bool _isMoving;

    public ShellModel(CoreSession session)
    {
        _session = session;
        Items = [.. ViewCatalog.All.Select(view => new NavigationItem(view, this))];
        _current = Items.FirstOrDefault(item => item.View.Id == session.Workspace.View) ?? Items[0];
        _history = new(new(_current.View.Id, null));
        _gamePath = session.GameFolder?.Path;
        session.PropertyChanged += (_, _) =>
        {
            // Miejsca z innej gry nic już nie znaczą.
            if (_gamePath != session.GameFolder?.Path)
                _history.Clear();
            _gamePath = session.GameFolder?.Path;
            Refresh();
        };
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
            if (_current != value)
                Move(() => _current = value);
        }
    }

    public bool CanGoBack => _history.CanGoBack;
    public bool CanGoForward => _history.CanGoForward;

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
    public void Show(string viewId, string path) => Show<IResourceView>(viewId, view => view.Show(path));

    /// <summary>Otwiera widok i od razu coś w nim robi. W historii to jeden krok.</summary>
    internal void Show<T>(string viewId, Action<T> action) => Move(() =>
    {
        _current = Items.First(item => item.View.Id == viewId);
        if (Content is T view)
            action(view);
    });

    /// <summary>Otwiera plik tam, gdzie jest co zobaczyć: w widoku Obiekt albo w jego folderze.</summary>
    public void Open(string path) =>
        Show(_session.Library?.GetFile(path) is { } file && !ResourceText.IsViewable(file) ? ViewIds.Assets : ViewIds.GameObject, path);

    public void GoBack() => Return(_history.CanGoBack, _history.GoBack);

    public void GoForward() => Return(_history.CanGoForward, _history.GoForward);

    /// <summary>Zapisuje to, co widoki pamiętają do następnego uruchomienia.</summary>
    public void Save()
    {
        foreach (var item in Items)
            (item.Content as IStateView)?.Save();
        _session.Workspace = _session.Workspace with { View = Current.View.Id };
    }

    internal void Follow(IPlaceView view)
    {
        view.Leaving += () =>
        {
            if (!_isMoving)
                UpdatePlace();
        };
        view.Moved += () =>
        {
            if (!_isMoving)
                Visit();
        };
    }

    /// <summary>Cała zmiana to jedno miejsce w historii, choć po drodze zmienia się widok i to, co w nim jest.</summary>
    private void Move(Action change)
    {
        if (_isMoving)
        {
            change();
            return;
        }
        UpdatePlace();
        _isMoving = true;
        try
        {
            change();
            _ = Content; // Nowy widok od razu zna swoje miejsce.
        }
        finally
        {
            _isMoving = false;
        }
        Visit();
    }

    private void Return(bool canReturn, Func<ShellPlace> step)
    {
        if (!canReturn)
            return;
        UpdatePlace();
        var place = step();
        _isMoving = true;
        try
        {
            _current = Items.First(item => item.View.Id == place.ViewId);
            if (place.Place is { } inside && Content is IPlaceView view)
                view.Restore(inside);
        }
        finally
        {
            _isMoving = false;
        }
        Refresh();
    }

    private void UpdatePlace() => _history.Update(FindPlace());

    private void Visit()
    {
        _history.Visit(FindPlace());
        Refresh();
    }

    private ShellPlace FindPlace() => new(Current.View.Id, (Current.Content as IPlaceView)?.Place);

    private void Refresh()
    {
        foreach (var item in Items)
            item.Refresh();
        PropertyChanged?.Invoke(this, new(null)); // null: odczytaj wszystkie właściwości
    }
}

public sealed class NavigationItem(ViewDescriptor view, ShellModel shell) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ViewDescriptor View => view;

    /// <summary>Widok albo null, gdy jeszcze go nie otwarto.</summary>
    internal FrameworkElement? Content { get; private set; }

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
        if (Content is null)
        {
            Content = view.Create();
            Content.DataContext = session;
            if (Content is IPlaceView place)
                shell.Follow(place);
        }
        return Content;
    }

    internal void Refresh() => PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
}
