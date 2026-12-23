using System.Numerics;
using Shantiri.Core;
using Shantiri.Render.Device;
using static Shantiri.Render.Device.Direct3D9;

namespace Shantiri.Render.Models;

/// <summary>Rzut modelu wzdłuż światła na prostokąt mapy cienia.</summary>
/// <param name="RowU">Zamienia punkt świata na położenie w poziomie mapy, od 0 do 1.</param>
/// <param name="HeightScale">Odwrotność wysokości, do której mapa rozróżnia przedmioty.</param>
internal sealed record ShadowProjection(Vector4 RowU, Vector4 RowV, float HeightScale)
{
    // Przy promieniach prawie poziomych cień nie ma końca, a rzut z gry traci sens.
    private const float MinSlope = 0.05f;

    // H5-Render: docs/pseudocode/shadows.md §2, VA 00471F60: dalej niż tyle od kamery cieni nie ma, a mapa nie sięga pod poziom gruntu.
    private const float SceneReach = 200, SceneFloor = -0.5f;

    /// <summary>Rzut widocznego kawałka sceny. Pojedynczy model mieści się na mapie cały, a scena nie.</summary>
    /// <param name="view">Kamera, której obraz ma mieć cienie.</param>
    // Gra przycina ostrosłup kamery do sceny dokładnie. Tu przecinają się dwa pudełka, więc mapa obejmuje trochę więcej.
    public static ShadowProjection? CreateForView(SceneLight light, Vector3 min, Vector3 max, ViewTransform view)
    {
        var (from, to) = (view.Eye, view.Eye);
        // Z wierszy macierzy obrazu wychodzi, jak szeroko kamera widzi na każdą jednostkę odległości.
        var (right, up) = (view.Right / new Vector3(view.Rows[0].X, view.Rows[0].Y, view.Rows[0].Z).Length(),
            view.Up / new Vector3(view.Rows[1].X, view.Rows[1].Y, view.Rows[1].Z).Length());
        foreach (var (x, y) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var corner = view.Eye + (view.Forward + right * x + up * y) * SceneReach;
            (from, to) = (Vector3.Min(from, corner), Vector3.Max(to, corner));
        }
        min.Z = Math.Max(min.Z, SceneFloor);
        (from, to) = (Vector3.Max(from, min), Vector3.Min(to, max));
        return from.X > to.X || from.Y > to.Y || from.Z > to.Z ? null : Create(light, from, to);
    }

    // H5-Render: docs/pseudocode/shadows.md §3, VA 00471F60. Dla jednego modelu mapa obejmuje jego pudełko.
    /// <returns>Null, gdy światło nie rzuca cieni.</returns>
    public static ShadowProjection? Create(SceneLight light, Vector3 min, Vector3 max)
    {
        var (pitch, yaw) = light.ShadowDirection ?? (light.Pitch, light.Yaw);
        var direction = LightConstants.FindDirection(pitch, yaw);
        if (direction.Z > -MinSlope || min.X > max.X)
            return null;
        return new(FindRow(Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitX))), FindRow(Vector3.Normalize(Vector3.Cross(direction, Vector3.UnitY))),
            1 / light.MaxShadowHeight);

        Vector4 FindRow(Vector3 axis)
        {
            var (middle, half) = (Vector3.Dot((min + max) / 2, axis), Vector3.Dot((max - min) / 2, Vector3.Abs(axis)));
            var size = Math.Max(half * 2, 0.001f) * 1.1f; // po 5% zapasu z każdej strony
            return new(axis / size, 0.5f - middle / size);
        }
    }
}

/// <summary>Mapa cienia: krycie to wysokość tego, co rzuca cień, a czarny kolor oznacza cień na każdej wysokości.</summary>
// H5-Render: docs/pseudocode/shadows.md §5, VA 00C450F0 (nieruchome), 00C45030 (ruchome)
internal sealed class ShadowMap : IDisposable
{
    // Gra ma tu domyślnie 512 punktów, więc cień w podglądzie jest dokładniejszy. Tę samą liczbę zna program ShadowVertex.
    private const int Side = 1024;
    private const float MinOpacity = 0.4f;
    private const int AlphaReference = 120;

    private readonly GraphicsDevice _device;
    private readonly List<ComObject> _objects = [];
    private readonly ComObject _surface, _depth, _vertexShader, _height, _shape;

    public ShadowMap(GraphicsDevice device, byte[] shaders)
    {
        _device = device;
        try
        {
            Texture = Keep(device.CreateTargetTexture(Side, Side));
            _surface = Keep(device.GetSurface(Texture));
            _depth = Keep(device.CreateDepth(Side, Side, 0));
            _vertexShader = Keep(device.CreateVertexShader(shaders, "ShadowVertex"));
            _height = Keep(device.CreatePixelShader(shaders, "ShadowHeight"));
            _shape = Keep(device.CreatePixelShader(shaders, "ShadowShape"));
        }
        catch
        {
            Dispose();
            throw;
        }

        ComObject Keep(ComObject value)
        {
            _objects.Add(value);
            return value;
        }
    }

    public ComObject Texture { get; }

    public void Dispose()
    {
        foreach (var item in _objects)
            item.Dispose();
    }

    /// <param name="content">Części sceny. Cień rzucają te, które mają to w materiale i są dość widoczne.</param>
    /// <param name="draw">Ustawia teksturę i ruch części o tym numerze i rysuje ją.</param>
    public void Draw(IReadOnlyList<ModelPart> content, IReadOnlyList<float> opacity, Action<int> draw)
    {
        const int all = 15, colors = 7, height = 8;
        const int noCull = 1, cullCounterclockwise = 3, less = 2, greaterOrEqual = 7, one = 2, zero = 1, add = 1, larger = 5;

        int[] casters = [.. Enumerable.Range(0, content.Count).Where(index => content[index].Material.CastsShadow && opacity[index] >= MinOpacity)];
        _device.Begin(_surface, _depth, new(1, 1, 1, 0));
        _device.SetVertexShader(_vertexShader);
        _device.Set(RenderState.DepthCompare, less);
        _device.Set(RenderState.DepthWrite, 1);
        _device.Set(RenderState.AlphaReference, AlphaReference);
        _device.Set(RenderState.AlphaCompare, greaterOrEqual);
        _device.Set(RenderState.SourceBlend, one);
        _device.Set(RenderState.TargetBlend, zero);

        // Nieruchome: najpierw wysokość pełnych, a potem kształt tych z dziurami. Pełne odrzuca wtedy test głębi, chyba że widać tylko ich tył.
        var still = casters.Where(index => !IsMoving(content[index]));
        DrawAll(still.Where(index => !HasHoles(content[index].Material)), _height, all, cullCounterclockwise);
        DrawAll(still, _shape, colors, noCull);
        // Ruchome rzucają cień całej siatki, także tam, gdzie tekstura ma dziurę. Tak robi gra.
        _device.ClearDepth();
        _device.Set(RenderState.TargetBlend, one);
        _device.Set(RenderState.BlendOperation, larger);
        DrawAll(casters.Where(index => IsMoving(content[index])), _height, height, cullCounterclockwise);
        _device.Set(RenderState.BlendOperation, add);
        _device.End();

        void DrawAll(IEnumerable<int> parts, ComObject shader, int channels, int cull)
        {
            _device.SetPixelShader(shader);
            _device.Set(RenderState.ColorWrite, channels);
            _device.Set(RenderState.Cull, cull);
            _device.Set(RenderState.Blend, channels == height ? 1 : 0);
            _device.Set(RenderState.AlphaTest, shader == _shape ? 1 : 0);
            foreach (var part in parts)
                draw(part);
        }
    }

    public static bool HasHoles(ModelMaterial material) => material.Alpha is MaterialAlpha.Test or MaterialAlpha.Transparent;

    // Założenie: ruchoma jest część z kośćmi. W grze mówi o tym rodzaj obiektu, na przykład postać, a tego sam model nie zapisuje.
    private static bool IsMoving(ModelPart part) => part.Mesh.Skin.Length > 0 || part.Material.IsDynamic;
}
