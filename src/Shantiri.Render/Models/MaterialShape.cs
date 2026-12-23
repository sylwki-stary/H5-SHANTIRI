using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Zmiany siatki, które zależą od materiału, a nie od czasu.</summary>
internal static class MaterialShape
{
    public static MeshPart Create(ModelPart part) => part.Material switch
    {
        { WindSpeed: not null } => part.Mesh with { Vertices = Array.ConvertAll(part.Mesh.Vertices, AddWind) },
        { Kind: MaterialKind.Surf } => part.Mesh with { Vertices = Array.ConvertAll(part.Mesh.Vertices, MoveSurf) },
        _ => part.Mesh,
    };

    // Amplituda kołysania rośnie z wysokością, a kierunek zależy od miejsca. Gra zapisuje ją w drugiej współrzędnej tekstury.
    // Do kąta dodaje miejsce na mapie i liczbę losową, żeby sąsiednie drzewa kołysały się inaczej. Podgląd ma jedno drzewo, więc tego nie dodaje.
    // H5-Render: docs/engine/06-geometry.md §4, VA 00AABDC0
    private static MeshVertex AddWind(MeshVertex vertex)
    {
        var (sin, cos) = MathF.SinCos((vertex.Position.X + vertex.Position.Y) * 0.2f);
        return vertex with { Texture2 = new(Truncate(cos), Truncate(sin)) };

        float Truncate(float side) => MathF.Truncate(side * vertex.Position.Z * 0.01f * 2048) / 2048;
    }

    // Przybój na modelu nie dostaje w grze zegara, więc stoi w jednej chwili fali. Druga liczba tekstury niesie przesunięcie fali
    // i jedynkę na krawędzi, która się przesuwa.
    // H5-Render: docs/pseudocode/water-sky.md §6, VA 00896890, program VS57
    private static MeshVertex MoveSurf(MeshVertex vertex)
    {
        var (x, phase, reach) = (vertex.Texture.X, vertex.Texture.Y, new Vector3(vertex.Texture2, 0));
        var edge = phase >= 1 ? 1 : 0;
        var time = phase - MathF.Floor(phase);
        var back = (2 * time - 1) * (2 * time - 1);
        var (move, alpha) = time < 0.5f ? (edge * (1 - back), 1 - back) : (edge - 0.5f * back, 1 - back);
        return vertex with
        {
            Position = vertex.Position + reach * move,
            Texture = new(2 * (x - MathF.Floor(x)), MathF.Floor(x) >= 1.5f ? 1 : 0),
            Color = vertex.Color & 0xFFFFFF | (uint)MathF.Round(alpha * 255) << 24,
        };
    }
}
