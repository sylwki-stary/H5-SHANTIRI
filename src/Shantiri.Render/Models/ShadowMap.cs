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

    // Mapę można w podglądzie oddalić bardziej niż w grze. Cienie sięgają wtedy dalej, żeby nie znikały.
    private const float ReachPerDistance = 2;

    /// <summary>Rzut widocznego kawałka sceny. Pojedynczy model mieści się na mapie cały, a scena nie.</summary>
    /// <param name="view">Kamera, której obraz ma mieć cienie.</param>
    /// <param name="distance">Odległość kamery od punktu, wokół którego krąży.</param>
    // Gra przycina ostrosłup kamery do sceny dokładnie. Tu jest przycięty tylko do jej wysokości, a w poziomie przecinają się dwa pudełka.
    public static ShadowProjection? CreateForView(SceneLight light, Vector3 min, Vector3 max, ViewTransform view, float distance = 0)
    {
        min.Z = Math.Max(min.Z, SceneFloor);
        var reach = Math.Max(SceneReach, distance * ReachPerDistance);
        // Z wierszy macierzy obrazu wychodzi, jak szeroko kamera widzi na każdą jednostkę odległości.
        var (right, up) = (view.Right / new Vector3(view.Rows[0].X, view.Rows[0].Y, view.Rows[0].Z).Length(),
            view.Up / new Vector3(view.Rows[1].X, view.Rows[1].Y, view.Rows[1].Z).Length());
        Vector3[] corners = [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(corner => view.Eye + (view.Forward + right * corner.Item1 + up * corner.Item2) * reach)];
        var (from, to) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var i = 0; i < 4; i++)
        {
            Include(view.Eye, corners[i]);
            Include(corners[i], corners[(i + 1) % 4]);
        }
        (from, to) = (Vector3.Max(from, min), Vector3.Min(to, max));
        return from.X > to.X || from.Y > to.Y || from.Z > to.Z ? null : Create(light, from, to);

        // Powiększa pudełko o ten odcinek krawędzi, który mieści się w wysokości sceny.
        void Include(Vector3 a, Vector3 b)
        {
            if (a.Z > b.Z)
                (a, b) = (b, a);
            if (a.Z > max.Z || b.Z < min.Z)
                return;
            var length = b.Z - a.Z;
            var (start, end) = length <= 0 ? (0, 1) : (Math.Max(0, (min.Z - a.Z) / length), Math.Min(1, (max.Z - a.Z) / length));
            var (first, last) = (Vector3.Lerp(a, b, start), Vector3.Lerp(a, b, end));
            (from, to) = (Vector3.Min(from, Vector3.Min(first, last)), Vector3.Max(to, Vector3.Max(first, last)));
        }
    }

    /// <summary>Czy pudełko sięga mapy cienia.</summary>
    /// <param name="half">Połowa wielkości pudełka.</param>
    public bool Covers(Vector3 center, Vector3 half)
    {
        return IsNear(RowU) && IsNear(RowV);

        bool IsNear(Vector4 row)
        {
            var axis = new Vector3(row.X, row.Y, row.Z);
            return MathF.Abs(Vector3.Dot(axis, center) + row.W - 0.5f) <= 0.5f + Vector3.Dot(Vector3.Abs(axis), half);
        }
    }

    /// <summary>
    /// Powiększenie i przesunięcie, które zamienia miejsce na mapie cienia na miejsce w obrazie chmur. Pierwsza współrzędna obrazu
    /// liczy się z V, a druga z U.
    /// </summary>
    // H5-Render: docs/pseudocode/shadows.md §1, VA 00C463BA
    public Vector4 FindCloudPlace(float seconds)
    {
        const float density = 0.02f, speedV = 2, speedU = 1, period = 100;
        var time = seconds % period;
        var (sizeU, sizeV) = (1 / new Vector3(RowU.X, RowU.Y, RowU.Z).Length(), 1 / new Vector3(RowV.X, RowV.Y, RowV.Z).Length());
        return new(sizeV * density, sizeU * density, (time * speedV - RowV.W * sizeV) * density, (time * speedU - RowU.W * sizeU) * density);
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
    /// <summary>Tyle punktów ma mapa w grze ze zwykłymi ustawieniami.</summary>
    public const int LeastSide = 512;

    private const float MinOpacity = 0.4f;
    private const int AlphaReference = 120;

    private readonly GraphicsDevice _device;
    private readonly int _side;
    private readonly List<ComObject> _objects = [];
    private readonly ComObject _surface, _depth, _vertexShader, _height, _shape;

    /// <param name="side">Bok mapy w punktach.</param>
    public ShadowMap(GraphicsDevice device, byte[] shaders, int side)
    {
        (_device, _side) = (device, side);
        try
        {
            Texture = Keep(device.CreateTargetTexture(side, side));
            _surface = Keep(device.GetSurface(Texture));
            _depth = Keep(device.CreateDepth(side, side, 0));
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

    /// <param name="parts">Części sceny. Cień rzucają te, które mają to w materiale i są dość widoczne.</param>
    /// <param name="draw">Ustawia miejsce, teksturę i ruch części i rysuje ją.</param>
    /// <param name="drawSprites">Rysuje cząsteczki, które mają taki cień.</param>
    public void Draw(IEnumerable<PlacedPart> parts, Action<PlacedPart> draw, Action<ParticleShadow> drawSprites)
    {
        const int none = 0, all = 15, colors = 7, height = 8;
        const int noCull = 1, cullCounterclockwise = 3, less = 2, greaterOrEqual = 7, one = 2, zero = 1, add = 1, larger = 5;

        PlacedPart[] visible = [.. parts];
        PlacedPart[] casters = [.. visible.Where(part => part.Content.Material.CastsShadow && part.Opacity >= MinOpacity)];
        _device.Begin(_surface, _depth, new(1, 1, 1, 0));
        _device.SetVertexConstants(56, new Vector4(1f / _side));
        _device.Set(RenderState.DepthCompare, less);
        _device.Set(RenderState.DepthWrite, 1);
        _device.Set(RenderState.AlphaReference, AlphaReference);
        _device.Set(RenderState.AlphaCompare, greaterOrEqual);
        _device.Set(RenderState.SourceBlend, one);
        _device.Set(RenderState.TargetBlend, zero);

        // Woda mapy zapisuje samą głębię, więc to, co jest pod nią, nie rzuca cienia.
        DrawAll(visible.Where(part => part.Content.Material.Kind == MaterialKind.AnimatedWater), _height, none, cullCounterclockwise);
        // Nieruchome: najpierw wysokość pełnych, a potem kształt tych z dziurami. Pełne odrzuca wtedy test głębi, chyba że widać tylko ich tył.
        var still = casters.Where(part => !IsMoving(part.Content));
        DrawAll(still.Where(part => !HasHoles(part.Content.Material)), _height, all, cullCounterclockwise);
        DrawAll(still, _shape, colors, noCull);
        drawSprites(ParticleShadow.Shape);
        // Ruchome rzucają cień całej siatki, także tam, gdzie tekstura ma dziurę. Tak robi gra.
        _device.ClearDepth();
        _device.Set(RenderState.TargetBlend, one);
        _device.Set(RenderState.BlendOperation, larger);
        DrawAll(casters.Where(part => IsMoving(part.Content)), _height, height, cullCounterclockwise);
        _device.Set(RenderState.Cull, noCull);
        drawSprites(ParticleShadow.Square);
        _device.Set(RenderState.BlendOperation, add);
        _device.End();

        void DrawAll(IEnumerable<PlacedPart> parts, ComObject shader, int channels, int cull)
        {
            _device.SetVertexShader(_vertexShader);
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
