using System.ComponentModel;

namespace Shantiri.Core;

/// <summary>Co widać na powierzchni modelu.</summary>
public enum SurfaceView
{
    /// <summary>Tekstury i materiały, tak jak w grze.</summary>
    Textured,

    /// <summary>Jednolita szara powierzchnia ze światłem i cieniem. Dziury z kanału alfa zostają.</summary>
    Plain,

    /// <summary>Same krawędzie trójkątów, także te z tyłu.</summary>
    Wires,
}

/// <summary>
/// Podstawowe opcje podglądu 3D. Są wspólne dla całego programu, więc wybór z jednego widoku działa też w pozostałych.
/// Nie zapisują się na dysku, żeby program po starcie pokazywał modele tak, jak wyglądają w grze.
/// </summary>
public sealed class PreviewOptions : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public SurfaceView Surface { get; set => Change(ref field, value); }

    // Przyciski wyboru zgłaszają też to, że przestały być wybrane. Liczy się tylko nowy wybór.
    public bool IsTextured { get => Surface == SurfaceView.Textured; set => Choose(value, SurfaceView.Textured); }
    public bool IsPlain { get => Surface == SurfaceView.Plain; set => Choose(value, SurfaceView.Plain); }
    public bool IsWires { get => Surface == SurfaceView.Wires; set => Choose(value, SurfaceView.Wires); }

    public bool HasSurface => Surface != SurfaceView.Wires;

    /// <summary>Krawędzie trójkątów na powierzchni modelu.</summary>
    public bool ShowsEdges { get; set => Change(ref field, value); }

    /// <summary>Kości i zaczepy pojedynczego modelu.</summary>
    public bool ShowsBones { get; set => Change(ref field, value); }

    private void Choose(bool isChosen, SurfaceView surface)
    {
        if (isChosen)
            Surface = surface;
    }

    private void Change<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new(null));
    }
}
