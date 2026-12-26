using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Jedno pociągnięcie pędzla po części. Zanim się skończy, model dostaje same obrazy w pamięci, bez zapisu i kompresji, żeby pędzel nadążał za myszą.
/// </summary>
/// <param name="pieces">Numery fragmentów podglądu, które należą do części.</param>
/// <param name="radius">Promień pędzla w jednostkach gry.</param>
/// <param name="reach">Kolejne miejsca dalej od siebie to skok na inną powierzchnię, więc nic ich nie łączy.</param>
/// <param name="open">Obrazy materiału: tekstura bez warstw, dotychczasowe malowanie i naklejki, które leżą na nim.</param>
internal sealed class PaintStroke(KitView view, IReadOnlyList<int> pieces, KitBrush brush, float radius, float reach, Func<int, (TextureImage Base, TextureImage Before, TextureImage? Decals)> open)
{
    // Miejsca pędzla zachodzą na siebie, żeby pociągnięcie było gładkie. Bardzo szybki ruch małym pędzlem ma je rzadziej.
    private const float Step = 0.35f;
    private const int MostSteps = 64;

    private sealed class Sheet
    {
        public required PaintSurface Surface { get; init; }
        public required TextureImage Base { get; init; }
        public required TextureImage Before { get; init; }
        public required TextureImage? Decals { get; init; }
        public required byte[] Mask { get; init; }
    }

    private readonly KitView _start = view;
    private readonly Dictionary<int, Sheet> _sheets = [];
    private readonly (int Material, PaintSurface Surface)[] _surfaces = [.. pieces.GroupBy(piece => view.Pieces[piece].Material).Select(group => (group.Key, PaintSurface.Create(group.Select(piece => view.Model.Parts[piece].Mesh))))];
    private BodySurface? _body;
    private (Vector3 Place, Vector3 Normal)? _last;

    /// <summary>Model z tym, co już namalowano.</summary>
    public KitView View { get; private set; } = view;

    /// <summary>Prowadzi pędzel do wskazanego miejsca.</summary>
    /// <param name="hit">Miejsce na jednym z fragmentów części.</param>
    public void Move(ModelHit hit)
    {
        var mesh = _start.Model.Parts[hit.Part].Mesh;
        var corners = Enumerable.Range(hit.Triangle * 3, 3).Select(corner => mesh.Vertices[mesh.Indices[corner]]).ToArray();
        var place = corners[0].Position * hit.Share.X + corners[1].Position * hit.Share.Y + corners[2].Position * hit.Share.Z;
        var normal = PaintSurface.Create([new MeshPart(corners, [0, 1, 2], [])]).FindFace(0);
        normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : corners[0].Normal;
        var touched = new HashSet<int>();
        if (_last is { } last && Vector3.Distance(last.Place, place) is > 0 and var distance && distance <= reach)
        {
            // Po drodze pędzel trzyma się powierzchni, a nie prostej między dwoma miejscami.
            _body ??= new([.. _surfaces.SelectMany(item => item.Surface.Indices.Select(index => (item.Surface.Places[index], item.Surface.Normals[index])))]);
            var steps = Math.Clamp((int)MathF.Ceiling(distance / (radius * Step)), 1, MostSteps);
            for (var step = 1; step < steps; step++)
            {
                var between = Vector3.Lerp(last.Place, place, (float)step / steps);
                var away = _body.Measure(between, out var direction);
                Dab(between - direction * away, Vector3.Lerp(last.Normal, normal, (float)step / steps), touched);
            }
        }
        Dab(place, normal, touched);
        _last = (place, normal);
        if (touched.Count == 0)
            return;
        var parts = View.Model.Parts.ToArray();
        foreach (var material in touched)
        {
            var sheet = _sheets[material];
            var image = PartPainter.Merge(sheet.Base, PartPainter.Paint(sheet.Before, sheet.Mask, brush));
            if (sheet.Decals is not null)
                image = PartPainter.Merge(image, sheet.Decals);
            foreach (var piece in pieces.Where(piece => _start.Pieces[piece].Material == material))
                parts[piece] = parts[piece] with { Material = parts[piece].Material with { Texture = (parts[piece].Material.Texture ?? new([image], true, true)) with { Levels = [image] } } };
        }
        View = View with { Model = View.Model with { Parts = parts } };
    }

    private void Dab(Vector3 place, Vector3 normal, HashSet<int> touched)
    {
        foreach (var (material, surface) in _surfaces)
        {
            if (!_sheets.TryGetValue(material, out var sheet))
            {
                if (!PartPainter.Reaches(surface, place, radius))
                    continue;
                var (image, before, decals) = open(material);
                _sheets.Add(material, sheet = new() { Surface = surface, Base = image, Before = before, Decals = decals, Mask = new byte[before.Width * before.Height] });
            }
            if (PartPainter.Dab(sheet.Surface, sheet.Mask, sheet.Before.Width, sheet.Before.Height, place, normal, radius, brush.Softness))
                touched.Add(material);
        }
    }

    /// <summary>Nowe malowanie materiałów, których dotknął pędzel.</summary>
    public IReadOnlyList<(int Material, TextureImage Layer)> Finish() =>
        [.. _sheets.Where(sheet => sheet.Value.Mask.Any(value => value > 0)).Select(sheet => (sheet.Key, PartPainter.Paint(sheet.Value.Before, sheet.Value.Mask, brush)))];
}
