using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Zamienia plik tekstowy na znaki. Teksty gry są w UTF-16 ze znacznikiem, a skrypty i XDB zwykle w UTF-8.</summary>
// H5-Render: docs/pseudocode/screens-tools-code.md (odczyt pliku tekstu: FEFF, potem znaki UTF-16)
internal static class TextDecoder
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static TextContent Read(byte[] file)
    {
        var (encoding, start, name) = file switch
        {
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2, "UTF-16"),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2, "UTF-16 z odwróconą kolejnością bajtów"),
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3, "UTF-8 ze znacznikiem"),
            // Założenie: bez znacznika o kodowaniu decyduje zawartość. Badania opisują tylko teksty ze znacznikiem.
            _ when file.Length >= 2 && file.Length % 2 == 0 && file.Contains((byte)0) => (Encoding.Unicode, 0, "UTF-16 bez znacznika"),
            _ when IsUtf8(file) => (Encoding.UTF8, 0, "UTF-8"),
            _ => (ZipArchiveReader.SystemAnsi, 0, "strona kodowa systemu"),
        };
        return new(encoding.GetString(file, start, file.Length - start), name);
    }

    private static bool IsUtf8(byte[] file)
    {
        try
        {
            StrictUtf8.GetCharCount(file);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
