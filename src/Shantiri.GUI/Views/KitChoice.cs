using System.ComponentModel;
using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Istniejący zestaw części i to, co można w nim zrobić z zaznaczonym modelem.</summary>
internal sealed record KitOption(KitFit Fit)
{
    public string Folder => Fit.Kit.Folder;
    public string Name => Fit.Kit.Name;
    public string Info => Fit.IsSame ? "Zestaw tego modelu"
        : Fit.Relative is { } relative ? $"Szkielet pasuje: {relative.Shared} z {relative.Bones} kości" : "Jako dodatek";
    public string Action => Fit.IsSame ? "Otwórz" : Fit.Relative is not null ? "Weź części…" : "Dodaj w całości";
    public string Help => Fit.IsSame ? "Przechodzi do tego zestawu w projektancie modeli"
        : Fit.Relative is not null ? "Dzieli ten model na części i pozwala wybrać, które dodać do zestawu"
        : "Szkielet nie pasuje, więc cały model staje się dodatkiem. Jego położenie, wielkość i kość ustawisz w projektancie.";

    /// <summary>Tekst dla czytników ekranu.</summary>
    public override string ToString() => $"{Name}, {Info}";
}

/// <summary>Co zrobić w projektancie modeli z plikiem zaznaczonym w zasobach: użyć go w istniejącym zestawie czy zacząć od niego nowy.</summary>
internal sealed class KitChoice(CoreSession session) : INotifyPropertyChanged
{
    private IResourceLibrary? _library;
    private KitUse? _use;
    private string _suggested = "";
    private int _reading;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Użytkownik otworzył ten panel.</summary>
    public event Action? Opened;

    public ResourceFile? File { get; private set; }

    /// <summary>Panel zostaje otwarty przy następnych plikach.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            if (value)
                Opened?.Invoke();
            Refresh();
        }
    }

    /// <summary>Plik może mieć model.</summary>
    public bool IsFor => KitUse.HasModel(File?.ObjectType);
    public bool IsShown => IsOpen && IsFor;

    /// <summary>Tekst zamiast wyboru albo pusty.</summary>
    public string Status { get; private set; } = "";
    public IReadOnlyList<KitOption> Kits { get; private set; } = [];
    public bool HasKits => Kits.Count > 0;

    // Nowy zestaw

    public bool CanStart => _use is not null;
    public string StartHint => _use is { HasBones: false } ? "Ten model nie ma szkieletu, więc program podzieli go tylko na osobne siatki. Plik gry się nie zmieni."
        : "Program podzieli ten model na części, które można wymieniać. Plik gry się nie zmieni.";
    public bool HasCopy => _use is { Copy: not null };

    /// <summary>Nowy zestaw ma zacząć od wersji z moda.</summary>
    public bool IsFromMod
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = true;

    public bool IsFromGame
    {
        get => !IsFromMod;
        set => IsFromMod = !value;
    }

    public string Name
    {
        get;
        set
        {
            field = value;
            Notify();
        }
    } = "";

    public bool CanCreate => IsShown && CanStart && Name.Trim().Length > 0;

    public ResourceFile? Model => _use?.Model;

    public void Show(IResourceLibrary? library, ResourceFile? file)
    {
        (_library, File) = (library, file);
        Refresh();
    }

    /// <summary>Czyta model i zestawy jeszcze raz, bo zmieniają się też w projektancie.</summary>
    public async void Refresh()
    {
        var reading = ++_reading;
        if (_use is not null && _use.Model != File)
            (_use, Kits) = (null, []);
        if (!IsShown || File is not { } file || _library is not { } library || session.ModelDesigner is not { } designer)
        {
            Notify();
            return;
        }
        if (!library.HasLinks)
        {
            Status = "Model będzie można wybrać, gdy skończy się odczyt powiązań między plikami.";
            Notify();
            return;
        }
        Status = _use is null ? "Sprawdzam, do których zestawów pasuje ten model." : "";
        Notify();
        try
        {
            var use = await Task.Run(() => designer.FindUse(library, file, [.. session.Kits.Load(out _).OrderBy(kit => kit.Name, StringComparer.CurrentCultureIgnoreCase)]));
            if (reading != _reading)
                return;
            (_use, Status) = (use, use is null ? "Ten plik nie pokazuje żadnego modelu." : "");
            Kits = [.. (use?.Kits ?? []).OrderBy(fit => fit.IsSame ? 0 : fit.Relative is not null ? 1 : 2).Select(fit => new KitOption(fit))];
            IsFromMod = true;
            if (use is not null && (Name.Trim().Length == 0 || Name == _suggested))
                Name = _suggested = file.ShortName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (reading != _reading)
                return;
            (_use, Kits, Status) = (null, [], $"Nie da się użyć tego modelu. {e.Message}");
        }
        Notify();
    }

    /// <summary>Podaje to, od czego zaczyna zestaw, i zwalnia pole nazwy dla następnego.</summary>
    public (ResourceFile Model, string Name, ModelCopy? Copy)? Take()
    {
        if (!CanCreate || _use is not { } use)
            return null;
        var taken = (use.Model, Name.Trim(), IsFromMod ? use.Copy : null);
        (_suggested, Name) = ("", "");
        return taken;
    }

    private void Notify() => PropertyChanged?.Invoke(this, new(null));
}
