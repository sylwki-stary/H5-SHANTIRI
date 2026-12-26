using System.ComponentModel;
using System.IO;
using System.Numerics;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Obrazek i opis jednej części modelu. Powstaje w tle.</summary>
internal sealed class PartPicture : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public BitmapSource? Image { get; private set; }
    public int Triangles { get; private set; }
    public IReadOnlyList<string> Bones { get; private set; } = [];
    public string Problem { get; private set; } = "";
    public bool IsReady { get; private set; }

    public void Show(BitmapSource? image, KitView? view, string problem)
    {
        (Image, Triangles, Bones, Problem, IsReady) = (image, view?.Triangles ?? 0, view?.Bones ?? [], problem, true);
        PropertyChanged?.Invoke(this, new(null));
    }
}

/// <summary>Rysuje obrazki części jeden po drugim, poza wątkiem okna. Gotowe pamięta do zmiany zestawu.</summary>
internal sealed class PartPictures(IModelRenderer? renderer)
{
    private const int Size = 112;
    private const float Yaw = 30, Pitch = -12, FieldOfView = 35;

    private readonly Dictionary<string, PartPicture> _known = [];
    private Task _last = Task.CompletedTask;
    private int _version;

    public SceneLight Light { get; set; } = SceneLight.Default;
    public Vector3 Background { get; set; }

    public void Clear()
    {
        _known.Clear();
        _version++;
    }

    /// <summary>Zapomina obrazki, których klucz zaczyna się od tego tekstu.</summary>
    public void Forget(string prefix)
    {
        foreach (var key in _known.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            _known.Remove(key);
    }

    public PartPicture Get(string key, Func<KitView> read)
    {
        if (_known.TryGetValue(key, out var known))
            return known;
        var picture = _known[key] = new();
        _last = Draw(_last, picture, read);
        return picture;
    }

    private async Task Draw(Task last, PartPicture picture, Func<KitView> read)
    {
        var (version, light, background) = (_version, Light, Background);
        await last;
        if (version != _version)
            return;
        var (image, view, problem) = await Task.Run<(BitmapSource?, KitView?, string)>(() =>
        {
            KitView? view = null;
            try
            {
                view = read();
                return (renderer is null || view.Triangles == 0 ? null : Draw(renderer, view.Model, light, background, Size), view, "");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or RenderException or ObjectDisposedException)
            {
                return (null, view, e.Message);
            }
        });
        if (version == _version)
            picture.Show(image, view, problem);
    }

    /// <param name="size">Bok obrazka w pikselach.</param>
    public static BitmapSource Draw(IModelRenderer renderer, ModelContent model, SceneLight light, Vector3 background, int size)
    {
        var radius = Math.Max(Vector3.Distance(model.Min, model.Max) / 2, 0.001f);
        var camera = new SceneCamera((model.Min + model.Max) / 2, radius / MathF.Sin(FieldOfView * MathF.PI / 360), Yaw, Pitch, FieldOfView);
        return ContentPreview.CreateImage(renderer.Draw(model, new(light, camera, size, size, background)), hasAlpha: false);
    }
}
