using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Przenosi zmiany użytkownika ze starej siatki części na nową. Numery trójkątów są w obu inne, więc miejsca szuka się po położeniu. To, co leży na
/// teksturze, przechodzi tylko wtedy, gdy nowa siatka ma ten sam układ tekstury.
/// </summary>
// To pomoc edytora, a nie zachowanie gry.
internal sealed class PartRenewer(ReadyPart before, ReadyPart after, float size)
{
    /// <summary>Naklejka i efekt mogą się przesunąć najwyżej o tyle wielkości modelu.</summary>
    private const float Reach = 0.05f;

    /// <summary>Punkt tekstury jest ten sam, gdy różni się o mniej niż tyle jej boku.</summary>
    private const float SameSpot = 0.03f;

    /// <summary>Tyle sprawdzonych miejsc musi leżeć na teksturze tam gdzie przedtem.</summary>
    private const float SameShare = 0.7f;
    private const int Samples = 3000;

    private readonly Corners _before = new(before), _after = new(after);

    /// <param name="part">Część z ustawieniami dla starej siatki.</param>
    /// <param name="lost">Czego nie dało się przenieść.</param>
    public KitPart Move(KitPart part, out IReadOnlyList<string> lost)
    {
        var missing = new List<string>();
        lost = missing;
        var (names, isSameLayout) = (FindNames(), part.HasLayers || part.Textures.Count > 0 || part.Dyes.Any(dye => dye.Spot is not null) ? HasSameLayout() : true);
        var removed = MoveRemoved(part.Removed);
        if (removed.Count == _after.Count)
        {
            removed = [];
            missing.Add("usunięte kawałki");
        }
        return part with
        {
            Removed = removed.Count == 0 ? [] : KitOrigin.Pack([.. removed]),
            Triangles = _after.Count - removed.Count,
            Textures = Keep(part.Textures, texture => MoveTexture(texture), "własna tekstura"),
            Paint = Keep(part.Paint, texture => MoveTexture(texture), "malowanie"),
            Dyes = Keep(part.Dyes, MoveDye, "kolory zmienione na fragmentach"),
            Decals = Keep(part.Decals, MoveDecal, "naklejki"),
            Effects = Keep(part.Effects, MoveEffect, "efekty przypięte do wskazanego miejsca"),
        };

        IReadOnlyList<T> Keep<T>(IReadOnlyList<T> known, Func<T, T?> move, string name) where T : class
        {
            T[] kept = [.. known.Select(move).OfType<T>()];
            if (kept.Length < known.Count)
                missing.Add(name);
            return kept.SequenceEqual(known) ? known : kept;
        }

        KitTexture? MoveTexture(KitTexture texture) => isSameLayout && names.TryGetValue(texture.Material, out var name) ? texture with { Material = name } : null;

        KitDye? MoveDye(KitDye dye)
        {
            if (dye.Spot is not { } spot)
                return dye;
            if (!isSameLayout || spot.Material >= before.Materials.Count || !names.TryGetValue(before.Materials[spot.Material].Name, out var name))
                return null;
            return dye with { Spot = spot with { Material = after.Materials.Index().First(material => material.Item.Name == name).Index } };
        }

        KitDecal? MoveDecal(KitDecal decal)
        {
            if (_before.Find(decal.Triangle) is not (>= 0 and var triangle))
                return null;
            var (a, b, c) = _before.Get(triangle);
            return FindPlace(a.Position + (b.Position - a.Position) * decal.B + (c.Position - a.Position) * decal.C) is var (number, share) ? decal with { Triangle = number, B = share.Y, C = share.Z } : null;
        }

        KitEffect? MoveEffect(KitEffect effect) => effect.Triangle is not { } number ? effect
            : _before.Find(number) is >= 0 and var triangle && FindPlace(_before.GetCenter(triangle)) is var (found, _) ? effect with { Triangle = found } : null;
    }

    /// <summary>Nowa nazwa każdego materiału. Gdy obie siatki mają po jednym, to ten sam, choćby nazywał się inaczej.</summary>
    private Dictionary<string, string> FindNames()
    {
        string[] known = [.. after.Materials.Select(material => material.Name)];
        var names = before.Materials.Select(material => material.Name).Where(known.Contains).Distinct().ToDictionary(name => name);
        if (names.Count == 0 && before.Materials.Count == 1 && known.Length == 1)
            names.Add(before.Materials[0].Name, known[0]);
        return names;
    }

    /// <summary>Trójkąt nowej siatki najbliżej tego miejsca.</summary>
    private (int Number, Vector3 Share)? FindPlace(Vector3 place)
    {
        var (triangle, share) = _after.Surface.FindNearest(place);
        if (triangle < 0)
            return null;
        var (a, b, c) = _after.Get(triangle);
        return Vector3.Distance(a.Position * share.X + b.Position * share.Y + c.Position * share.Z, place) <= Reach * size ? (_after.GetNumber(triangle), share) : null;
    }

    /// <summary>Trójkąt nowej siatki znika, gdy najbliższy mu trójkąt starej był usunięty.</summary>
    private HashSet<int> MoveRemoved(byte[] removed) => removed.Length == 0 || _before.Count == 0 ? []
        : [.. Enumerable.Range(0, _after.Count).AsParallel().Where(triangle => KitOrigin.Has(removed, _before.GetNumber(_before.Surface.FindNearest(_after.GetCenter(triangle)).Triangle))).Select(_after.GetNumber)];

    /// <summary>Czy te same miejsca części leżą w obu siatkach w tych samych miejscach tekstury.</summary>
    private bool HasSameLayout()
    {
        if (_before.Count == 0 || _after.Count == 0)
            return false;
        var step = Math.Max(1, _after.Count / Samples);
        int[] checks = [.. Enumerable.Range(0, _after.Count).Where(triangle => triangle % step == 0)];
        return checks.AsParallel().Count(triangle =>
        {
            var (nearest, share) = _before.Surface.FindNearest(_after.GetCenter(triangle));
            var ((a, b, c), (d, e, f)) = (_before.Get(nearest), _after.Get(triangle));
            var move = a.Texture * share.X + b.Texture * share.Y + c.Texture * share.Z - (d.Texture + e.Texture + f.Texture) / 3;
            // Tekstura się powtarza, więc przesunięta o cały bok wygląda tak samo.
            move -= new Vector2(MathF.Round(move.X), MathF.Round(move.Y));
            return move.Length() <= SameSpot;
        }) >= SameShare * checks.Length;
    }

    /// <summary>Wszystkie trójkąty części po kolei.</summary>
    private sealed class Corners
    {
        private readonly ImportedVertex[] _corners;
        private readonly int[] _numbers;

        public Corners(ReadyPart part)
        {
            _corners = [.. part.Meshes.SelectMany(mesh => mesh.Indices.Select(index => mesh.Vertices[index]))];
            _numbers = [.. part.Meshes.SelectMany(mesh => mesh.Numbers)];
            Surface = new([.. _corners.Select(vertex => (vertex.Position, vertex.Normal))]);
        }

        public BodySurface Surface { get; }
        public int Count => _corners.Length / 3;
        public int GetNumber(int triangle) => _numbers[triangle];
        public int Find(int number) => Array.IndexOf(_numbers, number);
        public (ImportedVertex A, ImportedVertex B, ImportedVertex C) Get(int triangle) => (_corners[triangle * 3], _corners[triangle * 3 + 1], _corners[triangle * 3 + 2]);
        public Vector3 GetCenter(int triangle) => Get(triangle) is var (a, b, c) ? (a.Position + b.Position + c.Position) / 3 : default;
    }
}
