using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Obrazy z pliku .glb. Każdy odczytuje się raz.</summary>
/// <param name="decode">Czyta obrazy inne niż PNG albo null, gdy nie ma czym.</param>
internal sealed class SceneImages(GltfScene scene, Func<byte[], TextureImage>? decode)
{
    private const int PlainSize = 16; // Mniejszy obraz DXT nie ma poziomu, którego używa gra.

    private readonly Dictionary<int, TextureImage?> _images = [];
    private readonly HashSet<int> _fitted = [];
    private readonly List<ImportNote> _notes = [];

    public IReadOnlyList<ImportNote> Notes => _notes;

    /// <summary>Obraz, który dostanie materiał, razem z jego kolorem i w rozmiarze dla gry. Null, gdy pliku z obrazem nie da się odczytać.</summary>
    public TextureImage? ReadTexture(int material) => Create(scene.Materials[material]) is { } image ? Fit(image, scene.Materials[material].Image) : null;

    public TextureImage Fit(TextureImage image, int number)
    {
        var fitted = DdsWriter.FitSize(image);
        if (fitted != image && _fitted.Add(number))
            _notes.Add(new($"Obraz {scene.Images[number].Name} miał {image.Width}×{image.Height}. Boki tekstury w grze to potęgi dwójki, więc ma teraz {fitted.Width}×{fitted.Height}.", false));
        return fitted;
    }

    /// <summary>Obraz materiału razem z jego kolorem.</summary>
    public TextureImage? Create(GltfMaterial material)
    {
        if (material.Image >= 0 && Read(material.Image) is not { })
            return null;
        var image = material.Image >= 0 ? Read(material.Image)! : new(PlainSize, PlainSize, [.. Enumerable.Repeat<byte>(255, PlainSize * PlainSize * 4)]);
        var color = material.Color;
        if (color == Vector4.One)
            return image;
        // Gra nie ma osobnego koloru materiału, więc trafia on do tekstury. W glTF jest liniowy, a tekstura w sRGB.
        float[] scale = [ToTexture(color.Z), ToTexture(color.Y), ToTexture(color.X), Math.Clamp(color.W, 0, 1)];
        return image with { Pixels = [.. image.Pixels.Select((value, i) => (byte)MathF.Round(value * scale[i % 4]))] };

        static float ToTexture(float value) => Math.Clamp(value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - 0.055f, 0, 1);
    }

    private TextureImage? Read(int number)
    {
        if (_images.TryGetValue(number, out var known))
            return known;
        var (name, file) = scene.Images[number];
        TextureImage? image = null;
        try
        {
            image = PngFile.IsPng(file) ? PngFile.Read(file) : decode?.Invoke(file);
        }
        catch (InvalidDataException)
        {
            // Zgłasza to wiersz niżej.
        }
        if (image is null)
            _notes.Add(new($"Nie odczytano obrazu {name}. Zapisz go w edytorze jako PNG.", true));
        else if (PngFile.IsPng(file))
            PackedPictures.Remember(image, file);
        _images.Add(number, image);
        return image;
    }
}
