using System.Numerics;
using Shantiri.Core;

namespace Shantiri.Render.Models;

/// <summary>Znajduje obiekt sceny albo trójkąt modelu, który widać w danym punkcie obrazu.</summary>
// Gra szuka myszą uproszczonych brył z bin/AIGeometries, a ozdoby mapy pomija na rzecz pola pod nimi, bo pyta o cel dla bohatera.
// H5-Render: docs/pseudocode/adventure-screen-code.md §6, VA 005913B0; docs/engine/06b-ray-trace.md, VA 00C86660
// Program ma pokazać to, na co patrzy użytkownik, więc sprawdza trójkąty, które rysuje. Dzięki temu da się wskazać także ozdobę.
internal static class ObjectFinder
{
    // Mniej kryjące miejsce tekstury, na przykład luka między liśćmi, nie zatrzymuje wzroku.
    private const int MinAlpha = 64;

    // Obiektu bez modelu szuka się w kuli wielkości pola mapy.
    private const float MarkRadius = 1;

    /// <param name="point">Miejsce na obrazie: od -1 do 1, w prawo i w górę.</param>
    /// <param name="aspect">Szerokość obrazu podzielona przez wysokość.</param>
    public static SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect)
    {
        var ray = CreateRay(camera, point, aspect);
        var (found, nearest) = ((SceneObject?)null, float.MaxValue);
        // Grunt nie jest obiektem, ale zasłania to, co jest za nim.
        foreach (var prop in scene.Props)
            Check(prop.Model, prop.Place, [], [], prop.Source);
        foreach (var model in pose?.Models ?? [])
            if (model.Source is not null)
                Check(model.Model, model.Place, model.Pose.Bones, model.Pose.Opacity, model.Source);
        if (pose is null)
            foreach (var actor in scene.Actors)
                if (actor.Source is not null)
                    Check(actor.Model, actor.Place, [], [], actor.Source);

        if (found is null && nearest < float.MaxValue)
        {
            var place = ray.Start + ray.Direction * nearest;
            var down = new Ray(place with { Z = 0 } + Vector3.UnitZ * 1000, -Vector3.UnitZ);
            // Późniejszy obiekt leży na wcześniejszym.
            found = scene.Marks.LastOrDefault(mark => mark.Ground.Any(part => FindHit(part, part.Mesh.Vertices, down, isGround: false, out _) < float.MaxValue))?.Source;
        }
        foreach (var mark in scene.Marks.Where(mark => mark.Ground.Count == 0))
            if (HitsBall(mark.Place, ray) is var distance && distance < nearest)
                (found, nearest) = (mark.Source, distance);
        return found;

        void Check(ModelContent model, Matrix4x4 place, Matrix4x4[] bones, float[] opacity, SceneObject? source)
        {
            if (!Matrix4x4.Invert(place, out var inverse))
                return;
            // Odległość na promieniu jest w obu układach ta sama, bo kierunek nie jest skracany.
            var local = new Ray(Vector3.Transform(ray.Start, inverse), Vector3.TransformNormal(ray.Direction, inverse));
            // Ruch wychodzi poza pudełko pozy z pliku.
            var margin = bones.Length > 0 ? (model.Max - model.Min) / 2 + new Vector3(1) : new(0.01f);
            if (!HitsBox(model.Min - margin, model.Max + margin, local))
                return;
            for (var i = 0; i < model.Parts.Count; i++)
            {
                if (opacity.ElementAtOrDefault(i) == 0 && opacity.Length > 0)
                    continue;
                var part = model.Parts[i];
                var distance = FindHit(part, Skinning.Move(part.Mesh, bones), local, isGround: source is null, out _);
                if (distance < nearest)
                    (found, nearest) = (source, distance);
            }
        }
    }

    /// <summary>Część i jej trójkąt, które widać w danym punkcie obrazu pojedynczego modelu.</summary>
    public static ModelHit? Find(ModelContent model, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect)
    {
        var ray = CreateRay(camera, point, aspect);
        var (found, nearest) = ((ModelHit?)null, float.MaxValue);
        for (var i = 0; i < model.Parts.Count; i++)
        {
            if (pose?.Opacity.ElementAtOrDefault(i) == 0 && pose.Opacity.Length > 0)
                continue;
            var distance = FindHit(model.Parts[i], Skinning.Move(model.Parts[i].Mesh, pose?.Bones ?? []), ray, isGround: false, out var hit);
            if (distance < nearest)
                (found, nearest) = (new(i, hit.Triangle, hit.Share), distance);
        }
        return found;
    }

    private static Ray CreateRay(SceneCamera camera, Vector2 point, float aspect)
    {
        var view = ViewTransform.Create(camera, camera.Target, 1, aspect);
        var half = MathF.Tan(camera.FieldOfView * MathF.PI / 360);
        return new(view.Eye, view.Forward + view.Right * (point.X * aspect * half) + view.Up * (point.Y * half));
    }

    /// <summary>Najbliższe trafienie w część albo największa liczba, gdy promień ją mija.</summary>
    private static float FindHit(ModelPart part, MeshVertex[] vertices, Ray ray, bool isGround, out (int Triangle, Vector3 Share) hit)
    {
        hit = (-1, Vector3.Zero);
        var material = part.Material;
        // Poświaty i niebo nie są niczym, co można wskazać. Przez wodę widać dno, a woda i ozdoby gruntu leżą na innych warstwach.
        if (material.IsAdditive || material.Kind == MaterialKind.Sky || isGround && material.Alpha is MaterialAlpha.Overlay or MaterialAlpha.Decal)
            return float.MaxValue;
        var nearest = float.MaxValue;
        var indices = part.Mesh.Indices;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var (a, b, c) = (vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]);
            var (ab, ac) = (b.Position - a.Position, c.Position - a.Position);
            var normal = Vector3.Cross(ab, ac);
            // Tył jednostronnej ściany jest niewidoczny, tak samo jak przy rysowaniu.
            var facing = -Vector3.Dot(normal, ray.Direction);
            if (facing == 0 || facing < 0 && !material.IsTwoSided)
                continue;
            var toStart = ray.Start - a.Position;
            var turned = Vector3.Cross(toStart, ray.Direction);
            var (v, w) = (Vector3.Dot(ac, turned) / facing, -Vector3.Dot(ab, turned) / facing);
            var distance = Vector3.Dot(toStart, normal) / facing;
            if (v < 0 || w < 0 || v + w > 1 || distance <= 0 || distance >= nearest)
                continue;
            if (isGround || IsSolid(material, a.Texture + (b.Texture - a.Texture) * v + (c.Texture - a.Texture) * w))
                (nearest, hit) = (distance, (i / 3, new(1 - v - w, v, w)));
        }
        return nearest;
    }

    private static bool IsSolid(ModelMaterial material, Vector2 place)
    {
        // Kawałek gruntu jest rysowany teksturami gruntu, a nie własną.
        if (material.Alpha == MaterialAlpha.Opaque || material.IsGround || material.Texture is not { Levels: [var image, ..] } texture || !float.IsFinite(place.X + place.Y))
            return true;
        var (x, y) = (Locate(place.X, image.Width, texture.WrapX), Locate(place.Y, image.Height, texture.WrapY));
        return image.Pixels[(y * image.Width + x) * 4 + 3] >= MinAlpha;

        static int Locate(float value, int size, bool wraps) => (int)Math.Clamp((wraps ? value - MathF.Floor(value) : value) * size, 0, size - 1);
    }

    private static bool HitsBox(Vector3 min, Vector3 max, Ray ray)
    {
        var (enter, exit) = (0f, float.MaxValue);
        for (var axis = 0; axis < 3; axis++)
        {
            var (start, step) = (ray.Start[axis], ray.Direction[axis]);
            if (step == 0)
            {
                if (start < min[axis] || start > max[axis])
                    return false;
                continue;
            }
            var (first, second) = ((min[axis] - start) / step, (max[axis] - start) / step);
            (enter, exit) = (Math.Max(enter, Math.Min(first, second)), Math.Min(exit, Math.Max(first, second)));
        }
        return enter <= exit;
    }

    private static float HitsBall(Vector3 center, Ray ray)
    {
        var toCenter = center - ray.Start;
        var (length, along) = (ray.Direction.LengthSquared(), Vector3.Dot(toCenter, ray.Direction));
        var gap = along * along - length * (toCenter.LengthSquared() - MarkRadius * MarkRadius);
        return gap < 0 || along <= 0 ? float.MaxValue : (along - MathF.Sqrt(gap)) / length;
    }

    private readonly record struct Ray(Vector3 Start, Vector3 Direction);
}
