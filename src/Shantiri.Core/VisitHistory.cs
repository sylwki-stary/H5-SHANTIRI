namespace Shantiri.Core;

/// <summary>Odwiedzone miejsca, jak w przeglądarce internetowej. Nowe miejsce kasuje to, co było „naprzód”.</summary>
public sealed class VisitHistory<T>(T start) where T : class
{
    private const int MaxPlaces = 200;

    private readonly List<T> _places = [start];
    private int _index;

    public T Current => _places[_index];
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index < _places.Count - 1;

    /// <summary>Ponowna wizyta w tym samym miejscu niczego nie dodaje.</summary>
    public void Visit(T place)
    {
        if (place.Equals(Current))
            return;
        _places.RemoveRange(_index + 1, _places.Count - _index - 1);
        _places.Add(place);
        if (_places.Count > MaxPlaces)
            _places.RemoveAt(0);
        _index = _places.Count - 1;
    }

    /// <summary>Zapamiętuje bieżące miejsce dokładniej, na przykład z tym, co jest w nim zaznaczone.</summary>
    public void Update(T place) => _places[_index] = place;

    public T GoBack() => CanGoBack ? _places[--_index] : Current;

    public T GoForward() => CanGoForward ? _places[++_index] : Current;

    /// <summary>Zostawia tylko bieżące miejsce.</summary>
    public void Clear()
    {
        _places.RemoveRange(_index + 1, _places.Count - _index - 1);
        _places.RemoveRange(0, _index);
        _index = 0;
    }
}
