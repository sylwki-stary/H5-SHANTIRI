using System.Globalization;
using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Przenosi tekstury i materiały z edytora. Połysk, odbicia i wszystko, czego glTF nie zna, zostaje z materiału gry.</summary>
/// <param name="decode">Czyta obrazy inne niż PNG albo null, gdy nie ma czym.</param>
internal sealed class MaterialImporter(ExchangeSource source, GltfScene scene, ModelEdits edits, Func<byte[], TextureImage>? decode)
{
    // Edytor, który zapisuje obraz na nowo, może zmienić pojedyncze jednostki koloru.
    private const int SameColor = 2;
    private const int PlainSize = 16; // Mniejszy obraz DXT nie ma poziomu, którego używa gra.

    private readonly Dictionary<int, TextureImage?> _images = [];
    private readonly HashSet<int> _fitted = [];
    private readonly Dictionary<int, string> _materials = [];
    private readonly SortedDictionary<int, string> _items = [];
    private readonly UniqueNames _names = new();
    private readonly List<ModelChange> _changes = [];
    private readonly List<ImportNote> _notes = [];

    public IReadOnlyList<ModelChange> Changes => _changes;
    public IReadOnlyList<ImportNote> Notes => _notes;

    /// <summary>Tekstury i materiały części, które są też w grze.</summary>
    /// <param name="pairs">Części z gry i numery materiałów, które mają w pliku.</param>
    public void Import(IReadOnlyList<(SourcePart Part, int Material)> pairs)
    {
        var known = new List<(SourceMaterial Old, int New, string Mesh, int[] Numbers)>();
        foreach (var group in pairs.GroupBy(pair => (pair.Part.Material, pair.Material)))
        {
            var (old, mesh) = (source.Materials[group.Key.Item1], group.First().Part.Name);
            int[] numbers = [.. group.Select(pair => pair.Part.Number)];
            if (group.Key.Item2 < 0)
                _changes.Add(new(ModelChangeKind.Texture, old.Name, ModelChangeState.Missing, "część nie ma w pliku materiału, więc zostaje ten z gry", mesh));
            else if (IsNameOf(scene.Materials[group.Key.Item2].Name, old.Name) && (old.Number >= 0 || scene.Materials[group.Key.Item2].Image < 0))
                known.Add((old, group.Key.Item2, mesh, numbers));
            else if (source.Materials.FirstOrDefault(material => material.Number >= 0 && IsNameOf(scene.Materials[group.Key.Item2].Name, material.Name)) is { } other)
            {
                SetItems(numbers, CopyItem(other.Number));
                _changes.Add(new(ModelChangeKind.Texture, old.Name, ModelChangeState.Changed, $"teraz jest to {other.Name}", mesh));
            }
            else
                SetItems(numbers, AddMaterial(group.Key.Item2, mesh));
        }

        // Jednego pliku DDS może używać kilka materiałów. Gdy zmieniły się tak samo, wystarczy podmienić plik.
        foreach (var group in known.GroupBy(item => item.Old.Texture))
        {
            (SourceMaterial Old, int New, string Mesh, int[] Numbers, TextureImage? Image)[] items = [.. group.Select(item => (item.Old, item.New, item.Mesh, item.Numbers, FindChange(item.Old, item.New)))];
            var isShared = items.Select(item => scene.Materials[item.New]).DistinctBy(material => (material.Image, material.Color)).Count() == 1
                && source.Materials.Where(material => material.Texture == group.Key).All(material => items.Any(item => item.Old == material));
            foreach (var (index, item) in items.Index())
                if (item.Image is null)
                    _changes.Add(new(ModelChangeKind.Texture, item.Old.Name, ModelChangeState.Same, "", item.Mesh));
                else if (group.Key is { } file && isShared)
                {
                    if (index == 0)
                        ReplaceTexture(file, item.Old, item.Image);
                    _changes.Add(new(ModelChangeKind.Texture, item.Old.Name, ModelChangeState.Changed, Describe(item.Old, item.Image), item.Mesh));
                }
                else
                {
                    SetItems(item.Numbers, CopyWithTexture(item.Old, AddTexture(item.Old.Name, item.Image, scene.Materials[item.New])));
                    _changes.Add(new(ModelChangeKind.Texture, item.Old.Name, ModelChangeState.Changed, Describe(item.Old, item.Image), item.Mesh));
                }
        }
    }

    /// <summary>Materiał dla części, której w grze nie ma.</summary>
    /// <param name="number">Miejsce na liście materiałów modelu.</param>
    public void ImportNew(int number, int material, string mesh) => SetItems([number],
        material >= 0 && scene.Materials[material].Game is null && source.Materials.FirstOrDefault(known => known.Number >= 0 && IsNameOf(scene.Materials[material].Name, known.Name)) is { } old ? CopyItem(old.Number) : AddMaterial(material, mesh));

    /// <summary>Czy materiał z pliku wygląda tak samo jak ten z gry.</summary>
    public bool IsUnchanged(SourceMaterial old, int number) => FindChange(old, number) is null;

    /// <summary>Obraz, który dostanie materiał, razem z jego kolorem i w rozmiarze dla gry. Null, gdy pliku z obrazem nie da się odczytać.</summary>
    public TextureImage? ReadTexture(int number) => CreateImage(scene.Materials[number]) is { } image ? Fit(image, scene.Materials[number].Image) : null;

    /// <summary>Zapisuje listę materiałów, jeśli się zmieniła.</summary>
    public void Finish()
    {
        if (_items.Count == 0)
            return;
        var model = edits.Find(source.Model);
        var items = model.CopyItems("Materials").ToList();
        // Gra przy zbyt krótkiej liście bierze dla dalszych części ostatni materiał. H5-Render: docs/engine/08-parts.md, VA 00B78C90
        var last = items.Count > 0 ? items[^1] : CreateMaterial(null, null);
        foreach (var (number, item) in _items)
        {
            while (items.Count <= number)
                items.Add(Renumber(last, items.Count));
            items[number] = Renumber(item, number);
        }
        model.SetItems("Materials", items);
    }

    public static bool IsNameOf(string imported, string name) => imported == name || SceneConverter.RemoveNumber(imported) == name;

    private void SetItems(int[] numbers, string item)
    {
        foreach (var number in numbers)
            _items[number] = item;
    }

    private string CopyItem(int number)
    {
        var text = edits.Find(source.Model).CopyItems("Materials");
        return text[number];
    }

    // Dwa obiekty w jednym pliku nie mogą mieć tego samego identyfikatora.
    private string Renumber(string item, int number)
    {
        const string start = " id=\"";
        var at = item.IndexOf(start, StringComparison.Ordinal) + start.Length;
        var close = item.IndexOf('>');
        return at < start.Length || at > close ? item : $"{item[..at]}item_{ModelEdits.CreateId($"{source.File.Path}|material|{number}").ToLowerInvariant()}{item[item.IndexOf('"', at)..]}";
    }

    /// <summary>Nowy obraz materiału albo null, gdy jest taki sam jak w grze.</summary>
    private TextureImage? FindChange(SourceMaterial old, int number)
    {
        var material = scene.Materials[number];
        if (material.Image < 0 && old.Look.Texture is null || material.Image < 0 && material.Color == Vector4.One)
            return null;
        if (CreateImage(material) is not { } image)
            return null;
        // Kilka tekstur z gry ma boki, które nie są potęgami dwójki. Bez zmiany w edytorze taka zostaje, jaka jest.
        if (old.Look.Texture?.Levels[0] is not { } known || known.Width != image.Width || known.Height != image.Height)
            return Fit(image, material.Image);
        for (var i = 0; i < image.Pixels.Length; i++)
            // Koloru pod pełną przezroczystością nie widać, a edytory go gubią.
            if (Math.Abs(image.Pixels[i] - known.Pixels[i]) > SameColor && (i % 4 == 3 || known.Pixels[i | 3] > SameColor))
                return Fit(image, material.Image);
        return null;
    }

    private TextureImage Fit(TextureImage image, int number)
    {
        var fitted = DdsWriter.FitSize(image);
        if (fitted != image && _fitted.Add(number))
            _notes.Add(new($"Obraz {scene.Images[number].Name} miał {image.Width}×{image.Height}. Boki tekstury w grze to potęgi dwójki, więc ma teraz {fitted.Width}×{fitted.Height}.", false));
        return fitted;
    }

    private TextureImage? CreateImage(GltfMaterial material)
    {
        if (material.Image >= 0 && ReadImage(material.Image) is not { })
            return null;
        var image = material.Image >= 0 ? ReadImage(material.Image)! : new(PlainSize, PlainSize, [.. Enumerable.Repeat<byte>(255, PlainSize * PlainSize * 4)]);
        var color = material.Color;
        if (color == Vector4.One)
            return image;
        // Gra nie ma osobnego koloru materiału, więc trafia on do tekstury. W glTF jest liniowy, a tekstura w sRGB.
        float[] scale = [ToTexture(color.Z), ToTexture(color.Y), ToTexture(color.X), Math.Clamp(color.W, 0, 1)];
        return image with { Pixels = [.. image.Pixels.Select((value, i) => (byte)MathF.Round(value * scale[i % 4]))] };

        static float ToTexture(float value) => Math.Clamp(value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1 / 2.4f) - 0.055f, 0, 1);
    }

    private TextureImage? ReadImage(int number)
    {
        if (_images.TryGetValue(number, out var known))
            return known;
        var (name, file) = scene.Images[number];
        TextureImage? image = null;
        try
        {
            image = PngFile.IsPng(file) ? PngFile.Read(file) : decode?.Invoke(file);
        }
        catch (InvalidDataException)
        {
            // Zgłasza to wiersz niżej.
        }
        if (image is null)
            _notes.Add(new($"Nie odczytano obrazu {name}. Zapisz go w edytorze jako PNG.", true));
        _images.Add(number, image);
        return image;
    }

    private static string Describe(SourceMaterial old, TextureImage image) => old.Look.Texture?.Levels[0] is { } known && (known.Width, known.Height) != (image.Width, image.Height)
        ? $"{image.Width}×{image.Height} zamiast {known.Width}×{known.Height}" : "nowy obraz";

    private void ReplaceTexture(ResourceFile file, SourceMaterial old, TextureImage image)
    {
        var format = DdsWriter.FindFormat(source.Library.Read(file, bytes => bytes));
        // Formaty bez półprzezroczystości zgubiłyby ją po cichu.
        if (format is DdsFormat.Dxt1 or DdsFormat.Rgb565 or DdsFormat.Argb1555 && HasSoftAlpha(image))
            format = DdsFormat.Dxt5;
        edits.SetFile(file, DdsWriter.Write(image, format));
        if (old.Look.Texture!.Levels[0] is { } known && (known.Width, known.Height) == (image.Width, image.Height))
            return;
        var texture = edits.Find(source.Library.ReadObject(source.MaterialFields[old.Number])!.Find("Texture")!);
        texture.SetValue("Width", $"{image.Width}");
        texture.SetValue("Height", $"{image.Height}");
    }

    private static bool HasSoftAlpha(TextureImage image)
    {
        for (var i = 3; i < image.Pixels.Length; i += 4)
            if (image.Pixels[i] is > 8 and < 247)
                return true;
        return false;
    }

    private string AddMaterial(int number, string mesh)
    {
        if (number < 0)
            return CreateMaterial(null, null);
        if (_materials.TryGetValue(number, out var known))
            return known;
        var material = scene.Materials[number];
        if (material.Game is { } game)
        {
            _changes.Add(new(ModelChangeKind.Texture, material.Name, ModelChangeState.New, game.IsRepainted ? "z własną teksturą" : "materiał innej jednostki z gry", mesh));
            return _materials[number] = CopyFrom(game, material);
        }
        var texture = CreateImage(material) is { } image ? AddTexture(material.Name, Fit(image, material.Image), material) : null;
        _changes.Add(new(ModelChangeKind.Texture, material.Name, ModelChangeState.New, material.Image < 0 ? "jednolity kolor" : "", mesh));
        return _materials[number] = CreateMaterial(texture, material);
    }

    /// <returns>Ścieżka obiektu Texture.</returns>
    private string AddTexture(string name, TextureImage image, GltfMaterial material)
    {
        name = _names.Add(ModelEdits.Clean(name));
        var format = DdsWriter.ChooseFormat(image);
        edits.AddFile($"{name}.dds", DdsWriter.Write(image, format));
        var wrap = (material.WrapX, material.WrapY) switch { (true, true) => "WRAP", (true, false) => "WRAP_X", (false, true) => "WRAP_Y", _ => "CLAMP" };
        return edits.AddFile($"{name}.(Texture).xdb", TextureObject.Create($"{name}.dds", format, image.Width, image.Height, wrap));
    }

    /// <summary>Materiał z gry z inną teksturą główną, zapisany w środku modelu.</summary>
    private string CopyWithTexture(SourceMaterial old, string texture) => Change(edits.Find(source.MaterialFields[old.Number]), copy => copy.SetLink("Texture", texture, "Texture"));

    /// <summary>Kopia materiału z innymi polami.</summary>
    private static string Change(ObjectText material, Action<ObjectText> change)
    {
        var copy = new XdbText(material.Text.File, Encoding.Latin1.GetBytes(material.Text.Copy(material.Node)));
        change(new(copy, copy.Root));
        // Materiał może pochodzić z pliku w innym folderze, więc odwołania względne trzeba zapisać od korzenia gry.
        return WrapMaterial(Encoding.Latin1.GetString(copy.Write(keepsFolder: false)));
    }

    /// <summary>Materiał innego modelu. Plik z materiałem tylko wskazuje, a zapisany w środku tamtego modelu przepisuje.</summary>
    private string CopyFrom(GameMaterial game, GltfMaterial look)
    {
        var from = game.Source;
        if (game.Number < 0 || game.Number >= from.MaterialFields.Count)
            return CreateMaterial(null, null);
        var texts = new ModelEdits(from.Library, from.File);
        var model = texts.Find(from.Model).Text;
        // Odwołania względne w tamtym pliku liczą się od jego folderu, więc trzeba je zapisać od korzenia gry.
        var placed = new XdbText(model.File, model.Write(keepsFolder: false));
        var text = new ObjectText(placed, placed.Root).CopyItems("Materials")[game.Number];
        var texture = game.IsRepainted && CreateImage(look) is { } image ? AddTexture(look.Name, Fit(image, look.Image), look) : null;
        if (texture is null && look.Finish is null)
            return text;
        var copy = new XdbText(model.File, Encoding.Latin1.GetBytes(text));
        return Change(from.MaterialFields[game.Number].Link is { File: not null, ObjectId: null } ? texts.Find(from.MaterialFields[game.Number])
            : new(copy, copy.Root.Children.First(child => child.Name == "Material")), material =>
        {
            if (texture is not null)
                material.SetLink("Texture", texture, "Texture");
            SetFinish(material, look);
        });
    }

    /// <summary>Połysk, odbicia, świecenie i przezroczystość.</summary>
    // H5-Render: docs/engine/09-materials.md §3 i §5, VA 00B83410, 00898E10. SpecColor gra czyta z pliku, ale go nie używa.
    private void SetFinish(ObjectText material, GltfMaterial look)
    {
        if (look.Finish is not { Fields: var fields } finish)
            return;
        if (fields.Gloss is 0)
            material.Set("Gloss", "<Gloss/>");
        else if (finish.Gloss is { } gloss)
            material.SetLink("Gloss", AddTexture($"{look.Name}_polysk", DdsWriter.FitSize(gloss), look), "Texture");
        if (fields.Gloss is > 0 || fields.Sharpness is not null)
            material.SetValue("SpecFactor", Format(finish.SpecFactor));
        if (fields.Mirror is { } mirror)
        {
            material.SetValue("MetalMirror", Format(mirror));
            if (mirror == 0)
                material.SetValue("DielMirror", "0");
        }
        if (fields.IsGlowing is { } isGlowing)
            material.SetValue("LightingMode", isGlowing ? "L_SELFILLUM" : "L_NORMAL");
        if (fields.Opacity is < 1)
            material.SetValue("AlphaMode", "AM_TRANSPARENT");

        static string Format(float value) => MathF.Round(value, 3).ToString(CultureInfo.InvariantCulture);
    }

    private static string WrapMaterial(string material) => $"<Item href=\"#n:inline(Material)\" id=\"item_0\">{material}</Item>";

    // Pola i ich kolejność jak w materiałach z gry, a wartości jak w zwykłym materiale bez połysku.
    private string CreateMaterial(string? texture, GltfMaterial? look)
    {
        var alpha = look?.Alpha switch { "MASK" => "AM_ALPHA_TEST", "BLEND" => "AM_TRANSPARENT", _ => "AM_OPAQUE" };
        var isDynamic = source.Materials.Any(material => material.Look.IsDynamic);
        var text = $"""
            <Material>
            {(texture is null ? "<Texture/>" : ObjectText.CreateLink("Texture", texture, "Texture"))}
            <Bump/>
            <SpecFactor>0</SpecFactor>
            <SpecColor><x>0</x><y>0</y><z>0</z></SpecColor>
            <Gloss/>
            <MetalMirror>0</MetalMirror>
            <DielMirror>0</DielMirror>
            <Mirror/>
            <CastShadow>true</CastShadow>
            <ReceiveShadow>true</ReceiveShadow>
            <Priority>0</Priority>
            <TranslucentColor><x>0</x><y>0</y><z>0</z></TranslucentColor>
            <FloatParam>0</FloatParam>
            <DetailTexture/>
            <DetailScale>5</DetailScale>
            <ProjectOnTerrain>false</ProjectOnTerrain>
            <LightingMode>{(look?.IsUnlit == true ? "L_SELFILLUM" : "L_NORMAL")}</LightingMode>
            <DynamicMode>{(isDynamic ? "DM_FORCE_DYNAMIC" : "DM_DONT_CARE")}</DynamicMode>
            <Is2Sided>{(look?.IsTwoSided == true ? "true" : "false")}</Is2Sided>
            <Effect>M_GENERIC</Effect>
            <AlphaMode>{alpha}</AlphaMode>
            <AffectedByFog>true</AffectedByFog>
            <AddPlaced>false</AddPlaced>
            <IgnoreZBuffer>false</IgnoreZBuffer>
            <BackFaceCastShadow>false</BackFaceCastShadow>
            </Material>
            """.ReplaceLineEndings("\r\n");
        if (look?.Finish is null)
            return WrapMaterial(text);
        var material = new XdbText(source.File, Encoding.Latin1.GetBytes(text));
        return Change(new(material, material.Root), change => SetFinish(change, look));
    }
}
