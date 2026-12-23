using System.Collections.ObjectModel;

namespace Shantiri.Core;

public enum MessageSeverity
{
    Error,
    Warning,
    Info,
}

/// <param name="ViewId">Widok, w którym użytkownik może zająć się sprawą (<see cref="ViewIds"/>), albo null.</param>
public sealed record Message(MessageSeverity Severity, string Text, string? ViewId = null);

/// <summary>
/// Aktualne braki i ostrzeżenia. Każde źródło podaje swój pełny stan, więc rozwiązany problem znika z listy.
/// Listę zmienia się tylko w wątku okna.
/// </summary>
public sealed class MessageLog
{
    private readonly Dictionary<string, Message[]> _bySource = [];
    private readonly ObservableCollection<Message> _items = [];

    public MessageLog() => Items = new(_items);

    public ReadOnlyObservableCollection<Message> Items { get; }

    /// <summary>Zastępuje wszystkie wcześniejsze komunikaty tego źródła.</summary>
    public void Report(string source, params Message[] messages)
    {
        foreach (var old in _bySource.GetValueOrDefault(source, []))
            _items.Remove(old);
        foreach (var message in messages)
            _items.Add(message);
        _bySource[source] = messages;
    }
}
