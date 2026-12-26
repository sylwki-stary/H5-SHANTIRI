using System.Runtime.CompilerServices;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Obrazy zapisane jako PNG. Ten sam obraz trafia do kilku części, a pakowanie dużej tekstury trwa.</summary>
internal static class PackedPictures
{
    private static readonly ConditionalWeakTable<TextureImage, byte[]> Known = [];

    public static byte[] Write(TextureImage image) => Known.GetValue(image, image => PngFile.Write(image));

    /// <summary>Zapamiętuje plik PNG, z którego jest ten obraz.</summary>
    public static void Remember(TextureImage image, byte[] file) => Known.AddOrUpdate(image, file);
}
