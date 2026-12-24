using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI;

/// <summary>Czyta obrazy, które zna Windows, na przykład JPEG. Tekstury gry i PNG czyta moduł Assets.</summary>
public static class PictureReader
{
    /// <exception cref="InvalidDataException">To nie jest obraz, który zna Windows.</exception>
    public static TextureImage Read(byte[] file)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var image = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            return new(image.PixelWidth, image.PixelHeight, pixels);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException("Windows nie zna tego obrazu.", e);
        }
    }
}
