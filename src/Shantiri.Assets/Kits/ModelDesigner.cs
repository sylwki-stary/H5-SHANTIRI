using System.Collections.Concurrent;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>Projektant modeli: zestawy części jednostek.</summary>
/// <param name="animator">Liczy ruch kości do pliku dla edytora.</param>
/// <param name="decode">Czyta obrazy inne niż PNG albo null, gdy nie ma czym.</param>
public sealed class ModelDesigner(IAnimator animator, Func<byte[], TextureImage>? decode = null) : IModelDesigner
{
    public ResourceFile? FindModel(IResourceLibrary library, ResourceFile file) =>
        file.Extension == ".xdb" ? SceneReader.TryRead(() => ExchangeSource.FindModel((ResourceLibrary)library, file)) is { Link: { File: { } model, ObjectId: null } } ? model : null : null;

    public ModelKit CreateKit(IResourceLibrary library, ResourceFile model, string name)
    {
        var clean = ModelExchange.FindOriginal((ResourceLibrary)library);
        var source = ModelExchange.ReadGame(clean, clean.GetFile(model.Path) ?? model, out _, _ => false);
        var mesh = new KitMesh(source.Parts);
        var (slots, cut) = CutPlanner.Plan(source, mesh);
        return new(name, model.Path) { Shape = mesh.Shape, Slots = slots, Cut = cut };
    }

    /// <summary>Uproszczone modele z mapy przygody mają w nazwie te litery. Ich części nie nadają się do zwykłych.</summary>
    private const string Simplified = "_LOD";

    /// <summary>Przy mniejszej części wspólnych kości pasują już tylko pojedyncze, na przykład głowa.</summary>
    // Zmierzone na Przystani: w jednej linii ulepszeń wspólne jest ponad 80% kości, a między liniami najwyżej jedna trzecia.
    private const float SmallestShare = 0.6f;

    public IReadOnlyList<ModelRelative> FindRelatives(IResourceLibrary library, string model, CancellationToken cancellation = default)
    {
        var clean = ModelExchange.FindOriginal((ResourceLibrary)library);
        if (clean.GetFile(model) is not { } own || FindSkeleton(clean, own) is not { } file)
            throw new InvalidDataException("Ten model nie ma szkieletu, więc nie da się znaleźć podobnych.");
        var skeleton = clean.Read(file, GrannyReader.ReadSkeleton);
        // Wiele modeli ma wspólny plik szkieletu.
        var known = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var found = new ConcurrentBag<ModelRelative>();
        Parallel.ForEach(clean.Files.Where(other => other.ObjectType == "Model" && other.Path != own.Path && !other.ShortName.EndsWith(Simplified, StringComparison.OrdinalIgnoreCase)),
            new ParallelOptions { CancellationToken = cancellation }, other =>
            {
                if (FindSkeleton(clean, other) is not { } bones)
                    return;
                var shared = known.GetOrAdd(bones.Path, _ => SceneReader.TryRead(() => new BoneMatch(clean.Read(bones, GrannyReader.ReadSkeleton), skeleton))?.Shared ?? 0);
                if (shared >= SmallestShare * skeleton.Bones.Count)
                    found.Add(new(other, shared, skeleton.Bones.Count));
            });
        return [.. found.OrderByDescending(relative => relative.Shared).ThenBy(relative => relative.Model.Path, StringComparer.OrdinalIgnoreCase)];
    }

    private static ResourceFile? FindSkeleton(ResourceLibrary library, ResourceFile model) =>
        SceneReader.TryRead(() => library.ReadObject(library.ReadObject(model).Find("Skeleton"))?.ContentFile);

    public IModelWorkshop Open(IResourceLibrary library, ModelKit kit, string folder) => new ModelWorkshop((ResourceLibrary)library, kit.Model, folder, animator, decode);
}
