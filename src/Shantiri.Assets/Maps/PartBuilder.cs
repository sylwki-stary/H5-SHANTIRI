using Shantiri.Core;

namespace Shantiri.Assets.Maps;

/// <summary>Zbiera trójkąty jednego materiału. Gdy numery wierzchołków się kończą, zaczyna następną część.</summary>
internal sealed class PartBuilder(ModelMaterial material)
{
    private const int MaxVertices = 60000;

    private readonly List<ModelPart> _ready = [];
    private readonly List<MeshVertex> _vertices = [];
    private readonly List<ushort> _indices = [];

    public IEnumerable<ModelPart> Finish()
    {
        Flush();
        return _ready;
    }

    /// <param name="vertices">Wierzchołki kawałka. Do części trafiają tylko te, których używają trójkąty.</param>
    public void Add(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<int> indices)
    {
        if (_vertices.Count + Math.Min(vertices.Length, indices.Length) > MaxVertices)
            Flush();
        var numbers = new int[vertices.Length];
        foreach (var index in indices)
        {
            if (numbers[index] == 0)
            {
                _vertices.Add(vertices[index]);
                numbers[index] = _vertices.Count;
            }
            _indices.Add((ushort)(numbers[index] - 1));
        }
    }

    private void Flush()
    {
        if (_indices.Count > 0)
            _ready.Add(new(new([.. _vertices], [.. _indices], []), material));
        _vertices.Clear();
        _indices.Clear();
    }
}
