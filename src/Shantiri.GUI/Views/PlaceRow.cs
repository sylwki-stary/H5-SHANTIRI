using System.ComponentModel;
using System.Globalization;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Jedna wartość położenia części: suwak i liczba.</summary>
/// <param name="color">Klucz koloru uchwytu na podglądzie, który robi to samo, albo null.</param>
/// <param name="limit">Najmniejsza i największa wartość, jaką można wpisać. Suwak ma węższy zakres.</param>
internal sealed class PlaceRow(string name, string? color, string unit, double minimum, double maximum, double step, (double Minimum, double Maximum) limit,
    Func<double> read, Action<double> write) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; } = name;
    public string? Color { get; } = color;

    /// <summary>Uchwyty mają teraz inne kierunki niż suwak, więc kolor łączyłby niewłaściwe pary.</summary>
    public Func<bool>? HasOtherAxes { get; init; }
    public bool HasColor => Color is not null && HasOtherAxes?.Invoke() != true;
    public string Unit { get; } = unit;
    public double Minimum { get; } = minimum;
    public double Maximum { get; } = maximum;
    public double Step { get; } = step;
    public double LargeStep { get; } = step * 10;

    /// <summary>Ile miejsc po przecinku pokazuje pole z liczbą.</summary>
    public int Digits { get; init; } = 1;

    public double Value
    {
        get => read();
        set
        {
            var next = Math.Round(Math.Clamp(value, limit.Minimum, limit.Maximum), 2);
            if (double.IsFinite(value) && Math.Abs(next - read()) > 0.004)
                write(next);
        }
    }

    public string Text
    {
        get => (Math.Round(read(), Digits) + 0.0).ToString(Digits > 1 ? "0.##" : "0.#", CultureInfo.CurrentCulture);
        set
        {
            // Po samym wejściu w pole i wyjściu z niego wartość ma zostać dokładna.
            if (value != Text && double.TryParse(value.Replace(',', '.').Trim('%', '°', 's', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                Value = number;
            Refresh();
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new(null));
}

/// <summary>To, co w części można zmienić na modelu.</summary>
internal sealed record PartFit(KitPlace Place, KitMotion Motion, bool HidesBody, IReadOnlyList<KitDye> Dyes, IReadOnlyList<KitTexture> Textures, KitFinish Finish, IReadOnlyList<KitEffect> Effects, byte[] Removed, int Triangles, IReadOnlyList<KitTexture> Paint,
    IReadOnlyList<KitDecal> Decals, KitShape Shape, string File, KitSource? Source)
{
    public static PartFit Read(KitPart part) => new(part.Place, part.Motion, part.HidesBody, part.Dyes, part.Textures, part.Finish, part.Effects, part.Removed, part.Triangles, part.Paint, part.Decals, part.Shape, part.File, part.Source);

    public KitPart Put(KitPart part) => part with { Place = Place, Motion = Motion, HidesBody = HidesBody, Dyes = Dyes, Textures = Textures, Finish = Finish, Effects = Effects, Removed = Removed, Triangles = Triangles,
        Paint = Paint, Decals = Decals, Shape = Shape, File = File, Source = Source };
}

/// <summary>Wygląd razem z ustawieniami części, czyli to, do czego wraca „Cofnij”.</summary>
internal sealed record KitWork(KitLook Look, IReadOnlyDictionary<string, PartFit> Parts)
{
    public static KitWork Read(ModelKit kit) => new(kit.Look, kit.Parts.ToDictionary(part => part.Id, PartFit.Read));

    /// <summary>Części dodane później zostają bez zmian.</summary>
    public ModelKit Put(ModelKit kit) => kit with { Look = Look, Parts = [.. kit.Parts.Select(part => Parts.TryGetValue(part.Id, out var known) ? known.Put(part) : part)] };

    /// <summary>Części, które w tym zestawie mają inne ustawienia.</summary>
    public IEnumerable<string> FindChanged(ModelKit kit) =>
        kit.Parts.Where(part => !Parts.TryGetValue(part.Id, out var known) || known != PartFit.Read(part)).Select(part => part.Id);
}
