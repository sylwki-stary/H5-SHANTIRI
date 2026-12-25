using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Kropla deszczu: wąska smużka, która leży wzdłuż swojego lotu.</summary>
/// <param name="Position">Dolny koniec smużki.</param>
/// <param name="Side">Kierunek w poprzek patrzenia, o długości 1.</param>
/// <param name="Direction">Kierunek smużki.</param>
internal readonly record struct RainDrop(EffectPicture Picture, Vector3 Position, Vector3 Side, Vector3 Direction)
{
    private const float Width = 0.033f, Length = 1.75f;

    // Krople są w kwadracie pól co pół jednostki wokół kamery, po tyle pól w każdą stronę.
    private const int Reach = 40;

    // Z tylu kolejnych chwil składa się obieg pola, a deszcz pada od razu we wszystkich.
    private const float DropTime = 200;

    // H5-Render: docs/pseudocode/rain.md §2, tablica 00F2D3C0
    private static readonly int[] Noise =
    [
        0x11, 0x2B, 0x1C8, 0x3AE, 0x20, 0xEA, 0x361, 0x5F, 0x141, 0x2F, 0x38D, 0x11C, 0x21F, 0x18C, 0xC1, 0x78,
        0x62, 0x310, 0x279, 0xA, 0x103, 0x4D, 0x76, 0x42, 0x399, 0x351, 0x164, 0x50, 0x1DB, 0xEB, 0xD5, 0x33A,
    ];

    /// <summary>Krople w jednej chwili. Zależą tylko od czasu i miejsca kamery.</summary>
    /// <param name="pictures">Obrazki kropel. Pusty nie rysuje swoich.</param>
    /// <param name="seconds">Sekundy od początku deszczu. Przez pierwszą gra nie pokazuje nic, a potem od razu prawie wszystko.</param>
    // H5-Render: docs/pseudocode/rain.md §2, VA 004748C0 i 00BF4AB0
    public static IReadOnlyList<RainDrop> Create(IReadOnlyList<EffectPicture?> pictures, Vector3 eye, float seconds)
    {
        // Między pierwszą a drugą chwilą przez błąd zaokrąglenia w grze brakuje co 64. kropli.
        var many = ((int)(seconds * 1000) >> 10) switch { <= 0 => 0, 1 => 63, _ => 64 };
        if (pictures.Count == 0 || many == 0)
            return [];
        var time = seconds * 97.65625f;
        var lift = (eye.Z - 40) * -2;
        var (centerX, centerY) = ((int)(2 * (eye.X - 0.1f * lift)), (int)(2 * (eye.Y - 0.2f * lift)));
        var drops = new List<RainDrop>((2 * Reach + 1) * (2 * Reach + 1));
        for (var y = centerY - Reach; y <= centerY + Reach; y++)
            for (var x = centerX - Reach; x <= centerX + Reach; x++)
            {
                var phase = ((Noise[(y + x * x) & 31] + 13 * y + 172 * x) & 0xFFFF) + time;
                var number = (int)(phase * (double)0.005f); // float 0.005 jest odrobinę za mały, tak jak w grze
                if ((number & 63) >= many || pictures[(number & 3) % pictures.Count] is not { } picture)
                    continue;
                var fall = phase - DropTime * number; // od 0 do 200
                var height = 40 - 0.5f * fall;
                var position = new Vector3(0.5f * x + 0.1f * fall + Scatter(-59) / 256f, 0.5f * y + 0.2f * fall + Scatter(67) / 256f,
                    height + 60 * MathF.Truncate((eye.Z - height) / 60) + Scatter(-127) * 0.078125f);
                var direction = new Vector3(0.2f * (Noise[(x * x) & 31] & 31) / 31 - 0.3f, 0.2f * (Noise[((y + x) * y) & 31] & 31) / 31 - 0.5f, 1);
                var side = Vector3.Cross(position - eye, Vector3.UnitZ);
                if (side != Vector3.Zero)
                    drops.Add(new(picture, position, Vector3.Normalize(side), direction));

                int Scatter(int factor) => ((factor * number) & 255) - 128;
            }
        return drops;
    }

    public void WriteCorners(Span<SpriteVertex> corners)
    {
        var image = Picture.Texture.Levels[0];
        var (left, bottom) = (0.5f / image.Width, 0.5f / image.Height);
        corners[0] = new(Position, new(left, bottom), uint.MaxValue);
        corners[1] = new(Position + Side * Width, new(1 - left, bottom), uint.MaxValue);
        corners[2] = new(Position + Side * Width + Direction * Length, new(1 - left, 1 - bottom), uint.MaxValue);
        corners[3] = new(Position + Direction * Length, new(left, 1 - bottom), uint.MaxValue);
    }
}
