using System.ComponentModel;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Jedna z możliwości na liście ustawień.</summary>
internal sealed record PerformanceChoice<T>(T Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Ustawienia grafiki i pamięci.</summary>
internal sealed class PerformanceModel : INotifyPropertyChanged
{
    private readonly CoreSession _session;
    private IReadOnlyList<GraphicsCard> _found = [];
    private string? _current;
    private string? _problem;
    private bool _isListing;

    public PerformanceModel(CoreSession session)
    {
        _session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CoreSession.SharpTextures))
                Refresh();
        };
        Cards = CreateCards();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Karta

    public IReadOnlyList<PerformanceChoice<string?>> Cards { get; private set; }

    // Lista bez zaznaczenia oddaje null, a to nie jest wybór użytkownika.
    public PerformanceChoice<string?>? Card
    {
        get => _isListing ? null : Cards.FirstOrDefault(card => card.Value == _session.Graphics.Card) ?? Cards[0];
        set
        {
            if (value is null || value.Value == _session.Graphics.Card)
                return;
            _session.Graphics = _session.Graphics with { Card = value.Value };
            _problem = _session.GraphicsOptions?.TellSystem(_found.FirstOrDefault(card => card.Id == value.Value));
            Refresh();
        }
    }

    public string CardText
    {
        get
        {
            var (chosen, isKnown) = (_session.Graphics.Card is { } id ? _found.FirstOrDefault(card => card.Id == id) : null, _found.Count > 0);
            return string.Join('\n', new[]
            {
                _current is { } name ? $"Podgląd rysuje teraz: {name}." : "",
                chosen is { IsReady: false } ? $"{chosen.Name} zacznie działać po ponownym uruchomieniu programu." : "",
                chosen is null && _session.Graphics.Card is not null && isKnown ? "Wybranej wcześniej karty nie ma w komputerze, więc program używa najmocniejszej." : "",
                _found.Count > 1 ? "Wybór karty zapisuje się też w ustawieniach grafiki Windows, tylko dla tego programu." : "",
                _problem ?? "",
            }.Where(text => text.Length > 0));
        }
    }

    /// <summary>Odczytuje karty jeszcze raz, bo zewnętrzną można podłączyć w każdej chwili.</summary>
    public async void FindCards()
    {
        if (_session.GraphicsOptions is not { } graphics)
            return;
        _found = await Task.Run(graphics.FindCards);
        _current = graphics.CurrentCard;
        // Karty mogą się odczytać, gdy widok jest już schowany. Lista gubi wtedy zaznaczenie i nie przyjmuje drugi raz tego samego,
        // więc po każdym odczycie zaznaczenie znika i wraca.
        Cards = CreateCards();
        _isListing = true;
        Refresh();
        _isListing = false;
        Refresh();
    }

    private IReadOnlyList<PerformanceChoice<string?>> CreateCards() =>
        [new(null, _found.FirstOrDefault(card => card.IsReady) is { } best ? $"Automatycznie: {best.Name}" : "Automatycznie"), .. _found.Select(card => new PerformanceChoice<string?>(card.Id, card.ToString()))];

    // Jakość

    public IReadOnlyList<PerformanceChoice<int>> Smoothings { get; } = [new(0, "Wyłączone"), new(2, "2 próbki"), new(4, "4 próbki"), new(8, "8 próbek")];
    public IReadOnlyList<PerformanceChoice<float>> Details { get; } = [new(1, "Zwykła"), new(1.5f, "Większa, 150%"), new(2, "Największa, 200%")];
    public IReadOnlyList<PerformanceChoice<int>> Shadows { get; } = [new(512, "Jak w grze"), new(1024, "Dokładne"), new(2048, "Bardzo dokładne"), new(4096, "Najdokładniejsze")];

    public PerformanceChoice<int>? Smoothing { get => Find(Smoothings, _session.Graphics.Smoothing); set => Change(value, (graphics, smoothing) => graphics with { Smoothing = smoothing }); }
    public PerformanceChoice<float>? Detail { get => Find(Details, _session.Graphics.Detail); set => Change(value, (graphics, detail) => graphics with { Detail = detail }); }
    public PerformanceChoice<int>? Shadow { get => Find(Shadows, _session.Graphics.ShadowSide); set => Change(value, (graphics, side) => graphics with { ShadowSide = side }); }
    public bool SharpTextures { get => _session.SharpTextures; set => _session.SharpTextures = value; }

    private void Change<T>(PerformanceChoice<T>? choice, Func<GraphicsSettings, T, GraphicsSettings> change)
    {
        if (choice is null)
            return;
        _session.Graphics = change(_session.Graphics, choice.Value);
        Refresh();
    }

    // Pamięć

    public IReadOnlyList<PerformanceChoice<CacheSize>> Caches { get; } = [new(CacheSize.Automatic, "Automatycznie, zależnie od pamięci"), new(CacheSize.Small, "Oszczędnie"), new(CacheSize.Large, "Jak najwięcej")];

    public PerformanceChoice<CacheSize>? Cache
    {
        get => Find(Caches, _session.Cache);
        set
        {
            if (value is null)
                return;
            _session.Cache = value.Value;
            Refresh();
        }
    }

    public string MemoryText { get; } = $"Komputer ma {Math.Round((double)CacheBudget.Memory / GraphicsCard.Gigabyte):N0} GB pamięci i {ResourceText.Count(Environment.ProcessorCount, "wątek procesora", "wątki procesora", "wątków procesora")}. Program jest 64-bitowy, więc może użyć ich wszystkich.";

    /// <summary>Wartość spoza listy mogła zostać wpisana w pliku ustawień.</summary>
    private static PerformanceChoice<T>? Find<T>(IReadOnlyList<PerformanceChoice<T>> choices, T value) => choices.FirstOrDefault(choice => Equals(choice.Value, value));

    private void Refresh() => PropertyChanged?.Invoke(this, new(null));
}
