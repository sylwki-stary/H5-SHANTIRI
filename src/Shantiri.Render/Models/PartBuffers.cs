using System.Numerics;
using System.Runtime.CompilerServices;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Część modelu na karcie graficznej, we własnym układzie współrzędnych.</summary>
internal sealed class PartBuffers : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly ComObject _vertices, _indices;

    public PartBuffers(GraphicsDevice device, ModelPart part)
    {
        (_device, Mesh) = (device, MaterialShape.Create(part));
        _vertices = device.CreateVertexBuffer<MeshVertex>(Mesh.Vertices, changes: true);
        try
        {
            _indices = device.CreateIndexBuffer(Mesh.Indices, changes: part.Material.Alpha == MaterialAlpha.Transparent);
        }
        catch
        {
            _vertices.Dispose();
            throw;
        }
        Moved = Mesh.Vertices;
    }

    public MeshPart Mesh { get; }

    /// <summary>Wierzchołki w bieżącej pozie, te same, które są na karcie.</summary>
    public MeshVertex[] Moved
    {
        get;
        private set
        {
            field = value;
            (Min, Max) = (new(float.MaxValue), new(float.MinValue));
            foreach (var vertex in value)
                (Min, Max) = (Vector3.Min(Min, vertex.Position), Vector3.Max(Max, vertex.Position));
        }
    }

    public Vector3 Min { get; private set; }
    public Vector3 Max { get; private set; }
    public Vector3 Center => (Min + Max) / 2;

    public void Move(Matrix4x4[] bones)
    {
        var moved = Skinning.Move(Mesh, bones);
        if (moved == Moved)
            return;
        Moved = moved;
        _device.WriteVertices<MeshVertex>(_vertices, moved);
    }

    /// <param name="forward">Kierunek patrzenia w układzie części.</param>
    public void Sort(Vector3 forward) => _device.WriteIndices(_indices, DrawOrder.SortTriangles(Mesh, Moved, forward));

    public void Draw() => _device.Draw(_vertices, Unsafe.SizeOf<MeshVertex>(), Mesh.Vertices.Length, _indices, Mesh.Indices.Length / 3);

    public void Dispose()
    {
        _vertices.Dispose();
        _indices.Dispose();
    }
}
