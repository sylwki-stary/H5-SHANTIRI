using System.Security.Cryptography;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Obrazy odczytane z plików części. Części pocięte z jednego modelu mają te same tekstury, więc każda czyta się i kompresuje tylko raz.</summary>
internal sealed class PictureCache
{
    private const int LeastKept = 8;

    private readonly Lock _lock = new();
    private readonly LinkedList<(string Key, TextureImage Image, IReadOnlyList<TextureImage> Levels)> _known = [];

    /// <summary>Obraz materiału i jego poziomy po kompresji. Null, gdy pliku z obrazem nie da się odczytać.</summary>
    public (TextureImage Image, IReadOnlyList<TextureImage> Levels)? Read(GltfScene scene, int number, MaterialImporter importer)
    {
        var material = scene.Materials[number];
        var key = $"{(material.Image < 0 ? "" : Convert.ToHexString(SHA256.HashData(scene.Images[material.Image].File)))}|{material.Color}";
        lock (_lock)
            for (var node = _known.First; node is not null; node = node.Next)
                if (node.Value.Key == key)
                {
                    _known.Remove(node);
                    _known.AddFirst(node);
                    return (node.Value.Image, node.Value.Levels);
                }
        var notes = importer.Notes.Count;
        if (importer.ReadTexture(number) is not { } image)
            return null;
        var levels = Compress(image);
        // Uwagę o tym obrazie musi dostać każdy, kto go czyta, więc taki czyta się za każdym razem.
        if (importer.Notes.Count == notes)
            lock (_lock)
            {
                _known.AddFirst((key, image, levels));
                if (_known.Count > LeastKept * CacheBudget.Times)
                    _known.RemoveLast();
            }
        return (image, levels);
    }

    /// <summary>Poziomy tekstury takie, jakie zapisze <see cref="MaterialImporter"/>.</summary>
    public static IReadOnlyList<TextureImage> Compress(TextureImage image) => DdsReader.ReadLevels(DdsWriter.Write(image, DdsWriter.ChooseFormat(image)));
}
