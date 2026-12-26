using System.Numerics;

namespace Shantiri.Core;

/// <summary>Animacja, którą da się odtworzyć na modelu obiektu.</summary>
/// <param name="Name">Nazwa, pod którą zna ją gra, na przykład idle00, albo nazwa pliku.</param>
/// <param name="Source">Skąd obiekt ją bierze, na przykład zestaw areny.</param>
/// <param name="Field">Pole, które prowadzi do obiektu BasicSkelAnim.</param>
public sealed record ModelAnimation(string Name, string Source, ResourceField Field)
{
    /// <summary>Odróżnia animacje jednego obiektu. Dwie nazwy tej samej animacji mają ten sam klucz.</summary>
    public string Key => Field.Link is { } link ? $"{link.Path}#{link.ObjectId}" : $"#{Field.Object?.Id}";

    /// <summary>Efekt, którego częścią jest model z tą animacją, albo null.</summary>
    public ResourceFile? Effect { get; init; }

    /// <summary>Plik z zestawem animacji, w którym jest ta nazwa, albo null.</summary>
    public ResourceFile? Set { get; init; }

    /// <summary>Nie jest to ruch, tylko cały przebieg efektu.</summary>
    public bool IsEffect => Field.Object is { Type: "Effect" };

    /// <summary>Pole z efektem, który obiekt mapy ma cały czas, bez względu na animację, albo null.</summary>
    public ResourceField? ObjectEffect { get; init; }
}

/// <param name="SpeedFactor">O ile gra przyspiesza klip.</param>
/// <param name="MovementSpeed">O ile jednostek na sekundę klip przesuwa model do przodu. Zero, gdy klip gra w miejscu.</param>
/// <param name="Problems">Czego podgląd nie pokazuje tak, jak gra.</param>
public sealed record AnimationContent(ClipContent Clip, float SpeedFactor, float MovementSpeed, IReadOnlyList<string> Problems)
{
    /// <summary>Cząsteczki, światła i modele, które grają razem z klipem, albo null.</summary>
    public EffectContent? Effect { get; init; }

    /// <summary>Smuga za bronią albo null.</summary>
    public TrailContent? Trail { get; init; }

    /// <summary>Dźwięk, który zaczyna się razem z klipem, albo null.</summary>
    public GameSound? Sound { get; init; }

    /// <summary>Przejazd kamery przez scenę albo null.</summary>
    public CameraFlight? Flight { get; init; }

    /// <summary>Dlaczego ta animacja nie porusza tym modelem. Puste, gdy porusza, model nie ma siatki albo to sam efekt, który ma własne modele.</summary>
    public IEnumerable<string> FindMismatch(ModelContent model, ModelAnimation animation)
    {
        if (model.Parts.Count == 0 || animation.IsEffect)
            yield break;
        if (model.Skeleton is not { } skeleton)
            yield return "Model nie ma szkieletu, więc animacja go nie porusza.";
        else if (model.Parts.All(part => part.Mesh.Skin.Length == 0))
            yield return "Siatka modelu nie jest połączona z kośćmi, więc animacja jej nie porusza.";
        else if (!Clip.Tracks.Select(track => track.Bone).Intersect(skeleton.Bones.Select(bone => bone.Name)).Any())
            yield return "Klip nie ma ruchu dla żadnej kości tego modelu.";
    }
}

/// <summary>Smuga, którą ciągną za sobą kości o nazwach zaczynających się od "SL_".</summary>
/// <param name="FadeSeconds">Po jakim czasie smuga znika.</param>
public sealed record TrailContent(ModelMaterial Material, float FadeSeconds);

/// <summary>Poza modelu w jednej chwili animacji.</summary>
/// <param name="Bones">Dla każdej kości ruch względem pozy z siatki. Puste, gdy klip nie porusza modelem.</param>
/// <param name="Opacity">Krycie każdej części modelu, od 0 do 1.</param>
public sealed record ModelPose(Matrix4x4[] Bones, float[] Opacity)
{
    public IReadOnlyList<ParticleSprite> Sprites { get; init; } = [];
    public IReadOnlyList<PointLight> Lights { get; init; } = [];

    /// <summary>Smugi za bronią, każda jako gotowa część w układzie modelu.</summary>
    public IReadOnlyList<ModelPart> Trails { get; init; } = [];

    /// <summary>Modele efektu. W każdej chwili jednej animacji są to te same modele, także wtedy, gdy ich nie widać.</summary>
    public IReadOnlyList<PosedModel> Models { get; init; } = [];

    /// <summary>Miejsce kamery w nagranym przejeździe albo null, gdy animacja go nie ma.</summary>
    public SceneCamera? Camera { get; init; }

    /// <summary>Sekundy od początku odtwarzania, zwykłym zegarem. Według nich przesuwają się tekstury.</summary>
    public float Seconds { get; init; }
}

/// <param name="Place">Miejsce modelu na scenie.</param>
public sealed record PosedModel(ModelContent Model, Matrix4x4 Place, ModelPose Pose)
{
    /// <summary>Kolor obrysu, gdy widok pokazuje obrysy, albo null, gdy obiekt go nie ma.</summary>
    public Vector4? Outline { get; init; }

    /// <summary>Obiekt, do którego należy model, albo null.</summary>
    public SceneObject? Source { get; init; }
}

/// <summary>Liczy pozy. Implementuje go moduł Animation. Można go wołać z dowolnego wątku.</summary>
public interface IAnimator
{
    /// <param name="time">Czas klipu w sekundach.</param>
    /// <param name="passed">Czas klipu, który minął we wcześniejszych powtórzeniach. Efekty bez końca liczą go dalej, a pozostałe zaczynają od nowa.</param>
    ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed = 0);

    /// <summary>Jednostki na polu bitwy, razem z efektami ich ruchów. Poza pasuje do modelu, który sam nie ma części.</summary>
    /// <param name="seconds">Zegar ruchomych tekstur.</param>
    ModelPose GetPose(IReadOnlyList<BattleActor> actors, float seconds);

    /// <summary>Miejsce kości względem nadrzędnej w jednej chwili klipu.</summary>
    /// <param name="track">Ścieżka tej kości z tego klipu.</param>
    BoneTransform GetTransform(ClipContent clip, BoneTrack track, float time);
}
