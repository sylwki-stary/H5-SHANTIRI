using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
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

    public ModelKit CreateKit(IResourceLibrary library, ResourceFile model, string name, ModelCopy? copy = null)
    {
        var clean = ModelExchange.FindOriginal((ResourceLibrary)library);
        if (copy is not null)
            clean = clean.WithFiles(ExchangeNotes.ReadFiles(copy.Content));
        var source = ModelExchange.ReadGame(clean, clean.GetFile(model.Path) ?? model, out _, _ => false);
        var mesh = new KitMesh(source.Parts);
        var (slots, cut) = CutPlanner.Plan(source, mesh);
        return new(name, model.Path) { Shape = mesh.Shape, Slots = slots, Cut = cut, Copy = copy?.Name };
    }

    public ModelCopy? FindCopy(IResourceLibrary library, ResourceFile model) => ModelExchange.FindCopy((ResourceLibrary)library, ModelExchange.FindOriginal((ResourceLibrary)library), model);

    /// <summary>Uproszczone modele z mapy przygody mają w nazwie te litery. Ich części nie nadają się do zwykłych.</summary>
    private const string Simplified = "_LOD";

    /// <summary>Przy mniejszej części wspólnych kości pasują już tylko pojedyncze, na przykład głowa.</summary>
    // Zmierzone na Przystani: w jednej linii ulepszeń wspólne jest co najmniej 76% kości, a między liniami najwyżej 44%.
    private const float SmallestShare = 0.6f;

    public IReadOnlyList<ModelRelative> FindRelatives(IResourceLibrary library, ModelKit kit, CancellationToken cancellation = default)
    {
        var game = (ResourceLibrary)library;
        var clean = ModelExchange.FindOriginal(game);
        if (clean.GetFile(kit.Model) is not { } own || FindSkeleton(clean, own) is not { } file)
            throw new InvalidDataException("Ten model nie ma szkieletu, więc nie da się znaleźć podobnych.");
        var skeleton = clean.Read(file, GrannyReader.ReadSkeleton);
        // Wiele modeli ma wspólny plik szkieletu.
        var known = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var found = new ConcurrentBag<ModelRelative>();
        Parallel.ForEach(clean.Files.Where(other => other.ObjectType == "Model" && other.Path != own.Path && !IsSimplified(other)),
            new ParallelOptions { CancellationToken = cancellation }, other =>
            {
                if (FindSkeleton(clean, other) is not { } bones)
                    return;
                var shared = known.GetOrAdd(bones.Path, _ => SceneReader.TryRead(() => new BoneMatch(clean.Read(bones, GrannyReader.ReadSkeleton), skeleton))?.Shared ?? 0);
                if (shared >= SmallestShare * skeleton.Bones.Count)
                    found.Add(new(other, shared, skeleton.Bones.Count));
            });
        found.Add(new(own, skeleton.Bones.Count, skeleton.Bones.Count));
        // Porównuje wszystkie pliki modelu, więc tylko tych, które pasują.
        foreach (var relative in found.ToArray())
        {
            cancellation.ThrowIfCancellationRequested();
            if (SceneReader.TryRead(() => ModelExchange.FindCopy(game, clean, relative.Model)) is { } copy)
                found.Add(relative with { Copy = copy });
        }
        return [.. found.Where(relative => relative.Model != own || relative.Copy?.Name != kit.Copy).OrderByDescending(relative => relative.Shared)
            .ThenBy(relative => relative.Model.Path, StringComparer.OrdinalIgnoreCase).ThenBy(relative => relative.Copy is null)];
    }

    public KitUse? FindUse(IResourceLibrary library, ResourceFile file, IReadOnlyList<ModelKit> kits)
    {
        if (FindModel(library, file) is not { } model)
            return null;
        var clean = ModelExchange.FindOriginal((ResourceLibrary)library);
        // Modelu, który jest tylko w modzie, nie ma na liście modeli z pasującym szkieletem.
        var original = clean.GetFile(model.Path);
        var bones = FindSkeleton((ResourceLibrary)library, model) is { } skeleton ? SceneReader.TryRead(() => ((ResourceLibrary)library).Read(skeleton, GrannyReader.ReadSkeleton)) : null;
        return new(model, bones is not null, SceneReader.TryRead(() => FindCopy(library, model)), [.. kits.Select(kit =>
            new KitFit(kit, kit.Model.Equals(model.Path, StringComparison.OrdinalIgnoreCase), original is null || IsSimplified(original) ? null : Compare(kit)))]);

        ModelRelative? Compare(ModelKit kit)
        {
            if (bones is null || clean.GetFile(kit.Model) is not { } own || FindSkeleton(clean, own) is not { } file || SceneReader.TryRead(() => clean.Read(file, GrannyReader.ReadSkeleton)) is not { } target)
                return null;
            var shared = new BoneMatch(bones, target).Shared;
            return shared >= SmallestShare * target.Bones.Count ? new(model, shared, target.Bones.Count) : null;
        }
    }

    private static bool IsSimplified(ResourceFile model) => model.ShortName.EndsWith(Simplified, StringComparison.OrdinalIgnoreCase);

    private static ResourceFile? FindSkeleton(ResourceLibrary library, ResourceFile model) =>
        SceneReader.TryRead(() => library.ReadObject(library.ReadObject(model).Find("Skeleton"))?.ContentFile);

    public LibraryAsset ReadAsset(string path) => AssetReader.Read(ModelWorkshop.ReadScene(path), Path.GetFileNameWithoutExtension(path), decode);

    /// <summary>Szkielety modeli z gry. Należą do jednego spisu, więc po wczytaniu gry od nowa powstają nowe.</summary>
    private readonly ConditionalWeakTable<ResourceLibrary, Lazy<(ResourceFile Model, SkeletonContent Bones)[]>> _skeletons = [];

    /// <summary>Na liście jednostek elementu nie ma więcej nazw, bo szkielet, który pasuje do tylu, i tak nie wskazuje żadnej grupy.</summary>
    private const int MostUnits = 40;

    public LibraryUnits FindUnits(IResourceLibrary library, IReadOnlyList<LibraryBone> bones, CancellationToken cancellation = default)
    {
        if (AssetReader.ToSkeleton(bones) is not { } own)
            return new([], "");
        var game = (ResourceLibrary)library;
        var known = _skeletons.GetValue(game, _ => new(() => ReadSkeletons(ModelExchange.FindOriginal(game)))).Value;
        cancellation.ThrowIfCancellationRequested();
        // Wiele modeli ma wspólny szkielet.
        var shares = known.Select(unit => unit.Bones).Distinct().AsParallel().Select(skeleton => (skeleton, Share: FindShare(own, skeleton))).ToDictionary(unit => unit.skeleton, unit => unit.Share);
        var found = known.Where(unit => shares[unit.Bones] >= SmallestShare).OrderByDescending(unit => shares[unit.Bones]).ThenBy(unit => unit.Model.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var palette = found.Select(unit => KitPalette.Find(unit.Model.Path)).FirstOrDefault(KitPalette.Common);
        return new([.. found.Select(unit => unit.Model.ShortName).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostUnits)], palette == KitPalette.Common ? "" : palette.Name);
    }

    /// <summary>Jaka część kości jednostki ma w tym szkielecie odpowiednik o tej samej nazwie i podobnej długości.</summary>
    private static float FindShare(SkeletonContent from, SkeletonContent unit) => unit.Bones.Count == 0 ? 0 : (float)new BoneMatch(from, unit).Shared / unit.Bones.Count;

    /// <summary>Czy siatka na tym szkielecie może ruszać się z tą jednostką.</summary>
    internal static bool IsFitting(SkeletonContent from, SkeletonContent unit) => FindShare(from, unit) >= SmallestShare;

    private static (ResourceFile, SkeletonContent)[] ReadSkeletons(ResourceLibrary clean)
    {
        var known = new ConcurrentDictionary<string, Lazy<SkeletonContent?>>(StringComparer.OrdinalIgnoreCase);
        return [.. clean.Files.Where(file => file.ObjectType == "Model" && !IsSimplified(file)).AsParallel().AsOrdered().Select(file => (File: file, Bones: FindSkeleton(clean, file) is { } bones
            ? known.GetOrAdd(bones.Path, _ => new(() => SceneReader.TryRead(() => clean.Read(bones, GrannyReader.ReadSkeleton)))).Value : null)).Where(unit => unit.Bones is not null).Select(unit => (unit.File, unit.Bones!))];
    }

    public IModelWorkshop Open(IResourceLibrary library, ModelKit kit, string folder) => new ModelWorkshop((ResourceLibrary)library, kit, folder, animator, decode);
}
