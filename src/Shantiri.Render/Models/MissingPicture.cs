using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Obraz, który gra podstawia w miejsce brakującej tekstury: białe kwadraty 4 × 4 na czarnym tle.</summary>
// H5-Render: docs/engine/09c-textures-detail.md §4, VA 00A9D850
internal static class MissingPicture
{
    private const int Side = 128, Square = 4;

    public static TextureImage Create()
    {
        var pixels = new byte[Side * Side * 4];
        for (var i = 0; i < Side * Side; i++)
        {
            var color = (i % Side & Square) == 0 && (i / Side & Square) == 0 ? byte.MaxValue : (byte)0;
            pixels.AsSpan(i * 4, 3).Fill(color);
            pixels[i * 4 + 3] = byte.MaxValue;
        }
        return new(Side, Side, pixels);
    }
}
