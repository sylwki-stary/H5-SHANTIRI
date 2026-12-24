using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <param name="Center">Środek paska fali.</param>
/// <param name="ToLand">Kierunek w stronę lądu.</param>
/// <param name="Phase">W jakiej części okresu fala jest na początku, od 0 do 1.</param>
/// <param name="IsSecondKind">Który z dwóch rozbryzgów tu pasuje.</param>
internal sealed record Shore(Vector2 Center, Vector2 ToLand, float Phase, bool IsSecondKind);

/// <summary>
/// Przybój: paski fal tam, gdzie głębokie morze styka się z lądem w obrębie jednego pola. Pasek nie ma jeszcze miejsca fali,
/// bo zmienia się ono z czasem i liczy je dopiero karta.
/// </summary>
// H5-Render: docs/pseudocode/crags-shore.md §5, VA 00C15BC0 i 00C15E60
internal static class Surf
{
    public const float Height = 1.55f;

    // Pasek zanika na końcach.
    private static readonly byte[] Alphas = [92, 222, 255, 222, 92];

    // O ile bliżej lądu sięga każdy punkt paska: prosty brzeg, woda w jednym rogu, ląd w jednym rogu.
    private static readonly float[][] Bends = [[0, 0, 0, 0, 0], [0.75f, 0.15f, -0.25f, 0.15f, 0.75f], [-0.75f, -0.15f, 0.25f, -0.15f, -0.75f]];

    public static (MeshVertex[] Vertices, int[] Indices, IReadOnlyList<Shore> Shores) Create(Terrain terrain)
    {
        var (vertices, indices, shores) = (new List<MeshVertex>(), new List<int>(), new List<Shore>());
        for (var y = 0; y < terrain.Height; y++)
            for (var x = 0; x < terrain.Width; x++)
                if (FindShore(terrain, x, y) is var (kind, center, toLand))
                    shores.Add(AddStrip(vertices, indices, new Vector2(x, y) * 2 + center * 2, toLand, Bends[kind]));
        return ([.. vertices], [.. indices], shores);
    }

    private static (int Kind, Vector2 Center, Vector2 ToLand)? FindShore(Terrain terrain, int x, int y)
    {
        var (a, b, c, d) = terrain.GetLevels(x, y);
        int[] levels = [a, b, c, d]; // przeciwnie do ruchu wskazówek zegara, od rogu (0, 0)
        if (levels.Any(level => level is > 0 and < Terrain.GroundLevel))
            return null;
        var isDeep = Array.ConvertAll(levels, level => level == 0);
        for (var turn = 0; turn < 4; turn++)
        {
            (int Kind, Vector2 Center, Vector2 ToLand)? found = (isDeep[turn], isDeep[(turn + 1) % 4], isDeep[(turn + 2) % 4], isDeep[(turn + 3) % 4]) switch
            {
                (false, false, true, true) => (0, new(0.5f), new(0, -1)),
                (true, false, false, false) => (1, new(0.25f), new(MathF.Sqrt(0.5f))),
                (false, true, true, true) => (2, new(0.25f), new(-MathF.Sqrt(0.5f))),
                _ => null,
            };
            if (found is var (kind, center, toLand))
                return (kind, Turn(center - new Vector2(0.5f), turn) + new Vector2(0.5f), Turn(toLand, turn));
        }
        return null;
    }

    private static Vector2 Turn(Vector2 place, int quarters)
    {
        for (; quarters > 0; quarters--)
            place = new(-place.Y, place.X);
        return place;
    }

    // Liczby losowe wynikają tu z miejsca, żeby obraz był za każdym razem taki sam.
    private static Shore AddStrip(List<MeshVertex> vertices, List<int> indices, Vector2 center, Vector2 toLand, float[] bends)
    {
        var random = new Random((int)(center.X * 2) * 7919 + (int)(center.Y * 2));
        var along = new Vector2(toLand.Y, -toLand.X);
        var start = center - 2 * along - toLand;
        var (first, phase, last) = (vertices.Count, random.NextSingle(), float.NaN);
        for (var i = 0; i < Alphas.Length; i++)
        {
            float shift;
            do
                shift = random.NextSingle() - 0.5f;
            while (MathF.Abs(shift - last) <= 0.3f);
            last = shift;
            var reach = (2 - bends[i] - shift * (1 / 3f + 2 / 3f * (1 - bends[i]))) * toLand;
            var color = (uint)Alphas[i] << 24 | 0xFFFFFF;
            var place = start + i * along;
            vertices.Add(new(new(place - 2 * toLand, Height), Vector3.UnitZ, new(1 + i / 8f, phase), reach, color)); // od strony wody
            vertices.Add(new(new(place, Height), Vector3.UnitZ, new(2 + i / 8f, phase + 1), reach, color)); // krawędź fali
        }
        for (var i = first; i < first + 8; i += 2)
            indices.AddRange([i + 2, i + 3, i, i + 1, i, i + 3]);
        return new(center, toLand, phase, random.Next(2) == 1);
    }
}
