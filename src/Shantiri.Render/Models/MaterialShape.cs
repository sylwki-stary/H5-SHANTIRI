using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Zmiany siatki, które zależą od materiału, a nie od czasu.</summary>
internal static class MaterialShape
{
    public static MeshPart Create(ModelPart part) => part.Material switch
    {
        { WindSpeed: not null } => part.Mesh with { Vertices = Array.ConvertAll(part.Mesh.Vertices, AddWind) },
        _ => part.Mesh,
    };

    // Amplituda kołysania rośnie z wysokością, a kierunek zależy od miejsca. Gra zapisuje ją w drugiej współrzędnej tekstury.
    // Do kąta dodaje jeszcze miejsce na mapie i liczbę losową. Tutaj robi to dopiero PlacedPart, bo jeden model stoi w wielu miejscach.
    // H5-Render: docs/engine/06-geometry.md §4, VA 00AABDC0
    private static MeshVertex AddWind(MeshVertex vertex)
    {
        var (sin, cos) = MathF.SinCos((vertex.Position.X + vertex.Position.Y) * 0.2f);
        return vertex with { Texture2 = new(Truncate(cos), Truncate(sin)) };

        float Truncate(float side) => MathF.Truncate(side * vertex.Position.Z * 0.01f * 2048) / 2048;
    }
}
