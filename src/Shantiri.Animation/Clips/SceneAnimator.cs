using System.Numerics;
using System.Runtime.CompilerServices;
using Shantiri.Core;

namespace Shantiri.Animation.Clips;

/// <summary>Rusza modelami sceny i kamerą, która przez nią przejeżdża.</summary>
internal static class SceneAnimator
{
    /// <summary>Dokłada do pozy efektów modele sceny, razem z ich własnymi efektami, i nieruchome światła.</summary>
    /// <param name="seconds">Sekundy od początku odtwarzania.</param>
    public static ModelPose AddActors(ModelPose pose, SceneContent scene, float seconds, IAnimator animator)
    {
        // Na mapie wiele obiektów ma ten sam model i ruch. Gdy zaczynają go razem, wystarczy policzyć pozę raz.
        var poses = new Dictionary<(ModelContent, AnimationContent?, float), ModelPose>(ByReference.Instance);
        PosedModel[] actors = [.. scene.Actors.Select(actor =>
        {
            if (!poses.TryGetValue((actor.Model, actor.Animation, actor.Delay), out var found))
                poses.Add((actor.Model, actor.Animation, actor.Delay), found = GetPose(actor, seconds - actor.Delay, animator));
            return new PosedModel(actor.Model, actor.Route is { } route ? actor.Place * Matrix4x4.CreateTranslation(route.Find(seconds)) : actor.Place, found) { Outline = actor.Outline, Source = actor.Source };
        })];
        return Merge(pose, actors, scene.Lights);
    }

    /// <summary>Dokłada do pozy ustawione modele razem z ich efektami.</summary>
    public static ModelPose Merge(ModelPose pose, IReadOnlyList<PosedModel> actors, IReadOnlyList<PointLight> lights) => pose with
    {
        Models = [.. actors.Where(actor => actor.Model.Parts.Count > 0), .. actors.SelectMany(PlaceModels), .. pose.Models],
        Sprites = [.. actors.SelectMany(PlaceSprites), .. pose.Sprites],
        Lights = [.. lights, .. actors.SelectMany(PlaceLights), .. pose.Lights],
        Trails = [.. actors.SelectMany(PlaceTrails), .. pose.Trails],
    };

    // Modele efektu należą do tego samego obiektu.
    private static IEnumerable<PosedModel> PlaceModels(PosedModel actor) =>
        actor.Place.IsIdentity && actor.Source is null ? actor.Pose.Models : actor.Pose.Models.Select(model => model with { Place = model.Place * actor.Place, Source = actor.Source });

    private static IEnumerable<ParticleSprite> PlaceSprites(PosedModel actor)
    {
        if (actor.Place.IsIdentity)
            return actor.Pose.Sprites;
        var scale = FindScale(actor.Place);
        return actor.Pose.Sprites.Select(sprite => sprite with
        {
            Position = Vector3.Transform(sprite.Position, actor.Place),
            Size = sprite.Size * scale,
            Area = sprite.Area is { } area ? area with { Place = area.Place * actor.Place } : null,
        });
    }

    private static IEnumerable<PointLight> PlaceLights(PosedModel actor) => actor.Place.IsIdentity ? actor.Pose.Lights
        : actor.Pose.Lights.Select(light => light with { Position = Vector3.Transform(light.Position, actor.Place), Radius = light.Radius * FindScale(actor.Place) });

    private static IEnumerable<ModelPart> PlaceTrails(PosedModel actor) => actor.Place.IsIdentity ? actor.Pose.Trails
        : actor.Pose.Trails.Select(trail => trail with
        {
            Mesh = trail.Mesh with
            {
                Vertices = Array.ConvertAll(trail.Mesh.Vertices, vertex => vertex with { Position = Vector3.Transform(vertex.Position, actor.Place) }),
            },
        });

    private static float FindScale(Matrix4x4 place) => Vector3.TransformNormal(Vector3.UnitX, place).Length();

    // Każdy model powtarza swój klip we własnym rytmie, a nie razem ze sceną.
    private static ModelPose GetPose(SceneActor actor, float seconds, IAnimator animator)
    {
        if (seconds < 0 && actor.Delay > 0 || actor.Animation is not { Clip.Duration: > 0 and var duration } animation)
            return new([], [.. actor.Model.Parts.Select(_ => 1f)]);
        var time = Math.Max(0, seconds * animation.SpeedFactor);
        return animator.GetPose(actor.Model, animation, time % duration, time - time % duration);
    }

    /// <summary>Rekordy porównują zawartość, a tu chodzi o ten sam obiekt.</summary>
    private sealed class ByReference : IEqualityComparer<(ModelContent Model, AnimationContent? Animation, float Delay)>
    {
        public static ByReference Instance { get; } = new();

        public bool Equals((ModelContent Model, AnimationContent? Animation, float Delay) x, (ModelContent Model, AnimationContent? Animation, float Delay) y) =>
            ReferenceEquals(x.Model, y.Model) && ReferenceEquals(x.Animation, y.Animation) && x.Delay == y.Delay;

        public int GetHashCode((ModelContent Model, AnimationContent? Animation, float Delay) item) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(item.Model), item.Animation is null ? 0 : RuntimeHelpers.GetHashCode(item.Animation), item.Delay);
    }

    /// <summary>Miejsce kamery w przejeździe.</summary>
    // H5-Render: docs/engine/16-camera.md §7, VA 007D2460: kąt widzenia zostaje z kamery sceny.
    // Kamera patrzy wzdłuż osi +Y kości, a Z jest nad nią: docs/pseudocode/camera.md §5.
    public static SceneCamera GetCamera(CameraFlight flight, float seconds)
    {
        var length = flight.Clip.Duration - flight.Start;
        var time = flight.Start + (length > 0 ? Math.Max(0, seconds * flight.Speed) % length : 0);
        var bone = new BoneMotion(flight.Skeleton, flight.Clip, speed: 0).Find("camera", time);
        var forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, bone));
        var (yaw, pitch) = (MathF.Atan2(-forward.X, forward.Y), MathF.Asin(Math.Clamp(forward.Z, -1, 1)));
        // Przechył to kąt między prawą stroną kości a poziomem. Kamera ma go odliczać od swojej prawej strony i od góry.
        var side = Vector3.TransformNormal(Vector3.UnitX, bone);
        var level = new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0);
        return flight.View with
        {
            Target = bone.Translation + forward * flight.View.Distance,
            Yaw = yaw * 180 / MathF.PI,
            Pitch = pitch * 180 / MathF.PI,
            Roll = MathF.Atan2(-Vector3.Dot(side, Vector3.Cross(level, forward)), Vector3.Dot(side, level)) * 180 / MathF.PI,
        };
    }
}
