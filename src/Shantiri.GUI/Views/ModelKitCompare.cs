using System.IO;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Porównanie z oryginałem: model z gry obok składanego, w tej samej animacji i od tej samej chwili.</summary>
internal sealed partial class ModelKitModel
{
    private (IModelWorkshop Workshop, ModelContent? Model, string Problem)? _original;
    private (ModelAnimation Animation, AnimationContent? Content)? _originalMove;
    private int _comparing;

    /// <summary>Widać oryginał obok składanego modelu. Ramka ikony i zakładka zestawu zajmują cały podgląd.</summary>
    public bool IsComparing
    {
        get => field && IsReady && IsCompose && !IsIconing;
        set
        {
            if (value == IsComparing)
                return;
            field = value;
            if (value)
                IsIconing = false;
            ShowComparison();
        }
    }

    public ModelContent? OriginalModel => IsComparing && _original is { } original && original.Workshop == _workshop ? original.Model : null;

    /// <summary>Oryginał gra swój własny ruch w swoim tempie, więc zmieniona animacja może trwać krócej albo dłużej.</summary>
    public ModelPose? OriginalPose
    {
        get
        {
            if (Spread > 0 || OriginalModel is not { } model || _originalMove is not { Content: { Clip.Duration: > 0 } content } move || Player.Selected?.Animation != move.Animation)
                return null;
            var time = Player.Elapsed * content.SpeedFactor;
            var repeats = MathF.Floor(time / content.Clip.Duration);
            return _session.Animator?.GetPose(model, content, time - repeats * content.Clip.Duration, repeats * content.Clip.Duration);
        }
    }

    public string OriginalText => OriginalModel is { } model ? $"Oryginał z gry, {CountTriangles(model)}"
        : IsComparing && _original is { } original && original.Workshop == _workshop ? original.Problem : "";
    public string ComparedText => IsComparing && Model is { } model ? $"Składany wygląd, {CountTriangles(model)}" : "";

    private static string CountTriangles(ModelContent model) => ResourceText.Count(model.Parts.Sum(part => part.Mesh.Indices.Length / 3), "trójkąt", "trójkąty", "trójkątów");

    /// <summary>Czyta oryginał i jego animację, gdy porównanie jest włączone i jeszcze ich nie ma.</summary>
    private async void ShowComparison()
    {
        TellComparison();
        if (!IsComparing || _workshop is not { } workshop || _kit is not { } kit)
            return;
        var animation = Player.Selected?.Animation;
        if (_original?.Workshop == workshop && _originalMove?.Animation == animation)
            return;
        var comparing = ++_comparing;
        var known = _original;
        var (model, problem, content) = await Task.Run(() =>
        {
            try
            {
                var original = known is { Model: not null } read && read.Workshop == workshop ? read.Model : workshop.Original;
                return (original, "", animation is null ? null : workshop.ShowMove(kit, new(), animation));
            }
            catch (Exception e) when (IsDiskProblem(e))
            {
                return ((ModelContent?)null, e.Message, (AnimationContent?)null);
            }
        });
        if (comparing != _comparing)
            return; // W tym czasie wybrano inną animację albo zestaw.
        (_original, _originalMove) = ((workshop, model, problem), animation is null ? null : (animation, content));
        TellComparison();
    }

    private void TellComparison()
    {
        foreach (var name in (string[])[nameof(IsComparing), nameof(OriginalModel), nameof(OriginalPose), nameof(OriginalText), nameof(ComparedText)])
            PropertyChanged?.Invoke(this, new(name));
    }
}
