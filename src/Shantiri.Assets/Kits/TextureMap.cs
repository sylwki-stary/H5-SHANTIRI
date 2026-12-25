using System.Numerics;
using Shantiri.Assets.Exchange;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Dzieli teksturę części na fragmenty, które leżą na niej osobno, na przykład kaptur i twarz. Autorzy modeli rozcinają teksturę zwykle tam, gdzie
/// zmienia się materiał, więc fragment to rzecz, którą chce się pomalować w całości.
/// </summary>
internal sealed class TextureMap
{
    // Lewa i prawa strona ciała często używają tego samego miejsca tekstury. To wtedy jeden fragment.
    private const float SameShare = 0.3f;

    // Karta graficzna miesza sąsiednie piksele, więc kolor musi wyjść trochę poza siatkę.
    private const int Margin = 4;

    private readonly int _width, _height;
    private readonly int[] _owners;
    private readonly List<int[]> _triangles = [];

    /// <param name="meshes">Wszystkie siatki z tym materiałem.</param>
    public TextureMap(IReadOnlyList<ImportedPart> meshes, int width, int height)
    {
        (_width, _height) = (width, height);
        var groups = new Groups();
        foreach (var mesh in meshes)
        {
            var edges = new Dictionary<((int, int), (int, int)), int>();
            var numbers = new int[mesh.Indices.Length / 3];
            for (var triangle = 0; triangle < numbers.Length; triangle++)
            {
                numbers[triangle] = groups.Add();
                var corners = GetCorners(mesh, triangle).Select(corner => ((int)MathF.Round(corner.X * 4096), (int)MathF.Round(corner.Y * 4096))).ToArray();
                for (var i = 0; i < 3; i++)
                {
                    var (a, b) = (corners[i], corners[(i + 1) % 3]);
                    var edge = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                    if (!edges.TryAdd(edge, numbers[triangle]))
                        groups.Join(edges[edge], numbers[triangle]);
                }
            }
            _triangles.Add(numbers);
        }

        // Fragmenty, które leżą na sobie, są jednym.
        var (pixels, sizes, shared) = (new int[width * height], new Dictionary<int, int>(), new Dictionary<(int, int), int>());
        Array.Fill(pixels, -1);
        foreach (var (mesh, numbers) in meshes.Zip(_triangles))
            for (var triangle = 0; triangle < numbers.Length; triangle++)
            {
                var own = groups.Find(numbers[triangle]);
                foreach (var pixel in FindPixels(GetCorners(mesh, triangle)))
                {
                    if (pixels[pixel] == own)
                        continue;
                    sizes[own] = sizes.GetValueOrDefault(own) + 1;
                    if (pixels[pixel] is >= 0 and var other)
                        shared[(other, own)] = shared.GetValueOrDefault((other, own)) + 1;
                    pixels[pixel] = own;
                }
            }
        foreach (var ((a, b), count) in shared)
            if (count >= SameShare * Math.Min(sizes[a], sizes[b]))
                groups.Join(a, b);

        var names = new Dictionary<int, int>();
        foreach (var numbers in _triangles)
            for (var triangle = 0; triangle < numbers.Length; triangle++)
            {
                var root = groups.Find(numbers[triangle]);
                if (!names.TryGetValue(root, out var name))
                    names.Add(root, name = names.Count);
                numbers[triangle] = name;
            }
        Count = names.Count;
        _owners = [.. pixels.Select(own => own < 0 ? -1 : names[groups.Find(own)])];
    }

    public int Count { get; }

    /// <summary>Numer fragmentu, do którego należy trójkąt.</summary>
    /// <param name="mesh">Numer siatki na liście, z której powstała mapa.</param>
    public int Find(int mesh, int triangle) => _triangles[mesh][triangle];

    /// <summary>Fragment w tym miejscu tekstury albo -1.</summary>
    public int Find(Vector2 place) => _owners[GetPixel((int)MathF.Floor(place.X * _width), (int)MathF.Floor(place.Y * _height))];

    /// <summary>Fragment każdego piksela razem z zapasem wokół, na którym leży sam brzeg siatki.</summary>
    public int[] FindWithMargin()
    {
        var owners = (int[])_owners.Clone();
        for (var step = 0; step < Margin; step++)
        {
            var before = (int[])owners.Clone();
            for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                    if (before[y * _width + x] < 0)
                        owners[y * _width + x] = new[] { before[GetPixel(x - 1, y)], before[GetPixel(x + 1, y)], before[GetPixel(x, y - 1)], before[GetPixel(x, y + 1)] }.Max();
        }
        return owners;
    }

    /// <summary>Wycinek tekstury z samym fragmentem. Reszta jest przezroczysta.</summary>
    public TextureImage Cut(TextureImage image, int fragment)
    {
        var (left, top, right, bottom) = (_width, _height, -1, -1);
        for (var i = 0; i < _owners.Length; i++)
            if (_owners[i] == fragment)
                (left, top, right, bottom) = (Math.Min(left, i % _width), Math.Min(top, i / _width), Math.Max(right, i % _width), Math.Max(bottom, i / _width));
        if (right < 0)
            return new(1, 1, new byte[4]);
        var (width, height) = (right - left + 1, bottom - top + 1);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if ((top + y) * _width + left + x is var from && _owners[from] == fragment)
                {
                    image.Pixels.AsSpan(from * 4, 3).CopyTo(pixels.AsSpan((y * width + x) * 4));
                    pixels[(y * width + x) * 4 + 3] = 255;
                }
        return new(width, height, pixels);
    }

    public static Vector2[] GetCorners(ImportedPart mesh, int triangle) => [.. Enumerable.Range(triangle * 3, 3).Select(corner => mesh.Vertices[mesh.Indices[corner]].Texture)];

    private int GetPixel(int x, int y) => (y % _height + _height) % _height * _width + (x % _width + _width) % _width;

    /// <summary>Piksele, których środek leży w trójkącie. Bardzo mały trójkąt dostaje jeden.</summary>
    private IEnumerable<int> FindPixels(Vector2[] corners)
    {
        var size = new Vector2(_width, _height);
        var (a, b, c) = (corners[0] * size, corners[1] * size, corners[2] * size);
        var (min, max) = (Vector2.Min(a, Vector2.Min(b, c)), Vector2.Max(a, Vector2.Max(b, c)));
        var area = Cross(b - a, c - a);
        var isFound = false;
        // Tekstura powtórzona wiele razy i tak zajmuje cały obraz.
        var (left, top) = ((int)MathF.Floor(min.X), (int)MathF.Floor(min.Y));
        var (right, bottom) = (Math.Min((int)max.X, left + _width - 1), Math.Min((int)max.Y, top + _height - 1));
        if (area != 0)
            for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                {
                    var point = new Vector2(x + 0.5f, y + 0.5f);
                    if (Cross(b - a, point - a) / area < 0 || Cross(c - b, point - b) / area < 0 || Cross(a - c, point - c) / area < 0)
                        continue;
                    isFound = true;
                    yield return GetPixel(x, y);
                }
        if (!isFound && (a + b + c) / 3 is var center)
            yield return GetPixel((int)MathF.Floor(center.X), (int)MathF.Floor(center.Y));
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>Zbiory rozłączne.</summary>
    private sealed class Groups
    {
        private readonly List<int> _parents = [];

        public int Add()
        {
            _parents.Add(_parents.Count);
            return _parents.Count - 1;
        }

        public int Find(int item)
        {
            while (_parents[item] != item)
                item = _parents[item] = _parents[_parents[item]];
            return item;
        }

        public void Join(int a, int b) => _parents[Find(b)] = Find(a);
    }
}
