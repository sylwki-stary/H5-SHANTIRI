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

    public IModelWorkshop Open(IResourceLibrary library, ModelKit kit, string folder) => new ModelWorkshop((ResourceLibrary)library, kit.Model, folder, animator, decode);
}
