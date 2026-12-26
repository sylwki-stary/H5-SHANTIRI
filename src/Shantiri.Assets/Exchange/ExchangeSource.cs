using System.Numerics;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Model z gry rozłożony na to, co ma odpowiednik w edytorze. Nazwy części, materiałów i animacji są niepowtarzalne, bo po nich wraca plik.</summary>
internal sealed class ExchangeSource
{
    private const string MeshName = "Siatka", MaterialName = "Materiał";

    private readonly HashSet<string> _problems = [];

    /// <param name="clips">Animacje obiektu.</param>
    /// <exception cref="InvalidDataException">Obiekt nie ma modelu, który da się wymieniać. Powód jest w treści.</exception>
    public ExchangeSource(ResourceLibrary library, ResourceFile file, IReadOnlyList<ClipLink> clips)
    {
        (Library, File) = (library, file);
        Model = FindModel(library, file) ?? throw new InvalidDataException("Ten obiekt nie ma własnego modelu. Otwórz model albo postać.");
        var model = library.ReadObject(Model)!;
        Geometry = model.Find("Geometry") is { } field && (field.Link ?? (object?)field.Object) is not null ? field : throw new InvalidDataException("Ten model jest pusty, bo nie wskazuje siatki.");
        var geometry = library.ReadObject(Geometry) ?? throw new InvalidDataException("Gra nie ma siatki tego modelu.");
        GeometryFile = geometry.ContentFile ?? throw new InvalidDataException("Gra nie ma pliku z danymi siatki.");
        GeometryObject = geometry;
        Content = library.Read(GeometryFile, GeometryReader.Read);

        SkeletonField = model.Find("Skeleton");
        SkeletonFile = library.ReadObject(SkeletonField)?.ContentFile;
        Skeleton = SkeletonFile is null ? null : LimitScale(library.Read(SkeletonFile, GrannyReader.ReadSkeleton));

        MaterialFields = model.Items("Materials");
        (Parts, Materials) = ReadParts(geometry);
        Clips = Skeleton is null ? [] : ReadClips(clips);
    }

    /// <summary>Ten sam model z inną siatką, na przykład z pliku. Szkielet i cała reszta zostają z gry.</summary>
    public ExchangeSource(ExchangeSource source, IReadOnlyList<SourcePart> parts, IReadOnlyList<SourceMaterial> materials)
    {
        (Library, File, Model, Geometry, GeometryObject, GeometryFile, Content) = (source.Library, source.File, source.Model, source.Geometry, source.GeometryObject, source.GeometryFile, source.Content);
        (SkeletonField, SkeletonFile, Skeleton, MaterialFields) = (source.SkeletonField, source.SkeletonFile, source.Skeleton, source.MaterialFields);
        (Parts, Materials, Clips) = (parts, materials, []);
    }

    /// <summary>Spis, z którego pochodzi model. Po eksporcie ma tylko pliki tego modelu.</summary>
    public ResourceLibrary Library { get; }

    /// <summary>Obiekt otwarty przez użytkownika, na przykład postać.</summary>
    public ResourceFile File { get; }

    /// <summary>Pole, które prowadzi do obiektu Model.</summary>
    public ResourceField Model { get; }
    public ResourceField Geometry { get; }
    public ResourceObject GeometryObject { get; }
    public ResourceFile GeometryFile { get; }
    public GeometryContent Content { get; }
    public ResourceField? SkeletonField { get; }
    public ResourceFile? SkeletonFile { get; }
    public SkeletonContent? Skeleton { get; }

    /// <summary>Lista materiałów z modelu.</summary>
    public IReadOnlyList<ResourceField> MaterialFields { get; }

    /// <summary>Części siatki, które mają jakieś trójkąty.</summary>
    public IReadOnlyList<SourcePart> Parts { get; }
    public IReadOnlyList<SourceMaterial> Materials { get; }
    public IReadOnlyList<SourceClip> Clips { get; }

    /// <summary>Czego nie udało się wziąć do pliku.</summary>
    public IReadOnlyCollection<string> Problems => _problems;

    /// <summary>Pole prowadzące do modelu, który widać po otwarciu tego obiektu, albo null.</summary>
    public static ResourceField? FindModel(ResourceLibrary library, ResourceFile file)
    {
        const int maxDepth = 4; // Chroni przed odwołaniami w kółko.
        ResourceField? field = new("", file.Path, []) { Link = new(file.Path, file, null, false) };
        for (var step = 0; step < maxDepth && library.ReadObject(field) is { } source; step++)
        {
            if (source.Type == "Model")
                return field;
            field = ObjectLook.Find(library, source) is { } look ? look.Model : source.Find("Model");
        }
        return null;
    }

    // Kolejność materiałów jak w ModelReader. H5-Render: docs/engine/08-parts.md, VA 00B78C90
    private (List<SourcePart> Parts, List<SourceMaterial> Materials) ReadParts(ResourceObject geometry)
    {
        var reader = new ModelReader(Library);
        var (parts, materials) = (new List<SourcePart>(), new List<SourceMaterial>());
        var (names, animated, quantities) = (geometry.Items("MeshNames"), geometry.Items("MeshAnimated"), geometry.Items("MaterialQuantities"));
        var (meshNames, materialNames) = (new UniqueNames(), new UniqueNames());
        var number = 0;
        for (var mesh = 0; mesh < Content.Meshes.Count; mesh++)
        {
            var name = meshNames.Add(mesh < names.Count && names[mesh].Text.Length > 0 ? names[mesh].Text : $"{MeshName} {mesh + 1}");
            var isRigid = mesh < animated.Count && !FieldValues.IsTrue(animated[mesh].Text);
            var quantity = quantities.Count == 0 ? 1 : mesh < quantities.Count ? (int)FieldValues.ToNumber(quantities[mesh]) : 0;
            for (var index = 0; index < quantity; index++, number++)
            {
                if (index >= Content.Meshes[mesh].Parts.Count || Content.Meshes[mesh].Parts[index] is not { Indices.Length: > 0 } content)
                    continue;
                // Dwie części jednej siatki muszą mieć różne materiały, bo edytor łączy trójkąty z tym samym.
                var used = Math.Min(number, MaterialFields.Count - 1);
                var material = materials.FindIndex(known => known.Number == used && !parts.Exists(part => part.Mesh == mesh && part.Material == materials.IndexOf(known)));
                if (material < 0)
                {
                    var look = used < 0 ? ModelReader.DefaultMaterial : reader.ReadMaterial(MaterialFields[used], used);
                    material = materials.Count;
                    materials.Add(new(materialNames.Add(FindMaterialName(used)), used, look, used < 0 ? null : FindTexture(MaterialFields[used])));
                }
                parts.Add(new(mesh, index, number, name, material, isRigid ? content with { Skin = [] } : LimitBones(content)));
            }
        }
        return (parts, materials);
    }

    // Kość ściśnięta prawie do zera (1e-12) ma w macierzy łączenia z siatką ogromne liczby i Blender gubi przy nich siatkę oraz ruch. Do wymiany
    // wystarczy skala, przy której takiej osi i tak nie widać. Szkielet w grze zostaje bez zmian.
    private static SkeletonContent LimitScale(SkeletonContent skeleton)
    {
        const float most = 50; // Większa gubi normalne, bo Blender trzyma je w 16 bitach.
        var max = most * skeleton.Bones.SelectMany(bone => Enumerable.Range(0, 3).Select(axis => GetLength(bone.InverseBind, axis))).Order().ElementAtOrDefault(skeleton.Bones.Count * 3 / 2);
        return skeleton with { Bones = [.. skeleton.Bones.Select(bone => bone with { InverseBind = Limit(bone.InverseBind) })] };

        static float GetLength(Matrix4x4 matrix, int axis) => new Vector3(matrix[0, axis], matrix[1, axis], matrix[2, axis]).Length();

        Matrix4x4 Limit(Matrix4x4 matrix)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                var length = GetLength(matrix, axis);
                for (var row = 0; row < 4 && length > max; row++)
                    matrix[row, axis] *= max / length;
            }
            return matrix;
        }
    }

    // Niektóre siatki z gry wskazują kości, których ich szkielet nie ma. Podgląd bierze wtedy ostatnią (Render/Models/Skinning.cs), więc tak samo
    // wygląda plik .glb. To założenie: badania nie mówią, co robi gra.
    private MeshPart LimitBones(MeshPart part)
    {
        if (Skeleton is not { Bones.Count: > 0 and var count } || part.Skin.All(skin => Limit(skin) == skin))
            return part;
        return part with { Skin = [.. part.Skin.Select(Limit)] };

        SkinWeights Limit(SkinWeights skin)
        {
            var bones = 0u;
            for (var shift = 0; shift < 32; shift += 8)
                bones |= Math.Min(skin.Bones >> shift & 255, (uint)count - 1) << shift;
            return skin with { Bones = bones };
        }
    }

    private string FindMaterialName(int number)
    {
        var field = number < 0 ? null : MaterialFields[number];
        return (field?.Link?.File ?? TryRead(() => Library.ReadObject(TryRead(() => Library.ReadObject(field))?.Find("Texture")))?.ContentFile)?.ShortName is { } name
            ? Path.GetFileNameWithoutExtension(name) : $"{MaterialName} {number + 1}";
    }

    private ResourceFile? FindTexture(ResourceField material) => TryRead(() => Library.ReadObject(Library.ReadObject(material)?.Find("Texture")))?.ContentFile;

    private List<SourceClip> ReadClips(IReadOnlyList<ClipLink> links)
    {
        var (clips, names) = (new List<SourceClip>(), new UniqueNames());
        var (missing, broken) = (new List<string>(), new List<string>());
        foreach (var link in links)
        {
            if (Library.GetFile(link.Path) is not { } file || TryRead(() => Library.ReadObject(file, link.Id))?.ContentFile is not { } data)
            {
                missing.Add(link.Name);
                continue;
            }
            // Dwie nazwy często mają ten sam ruch. W edytorze jest on wtedy raz.
            if (clips.FindIndex(clip => clip.Data == data) is >= 0 and var known)
                clips[known] = clips[known] with { Links = [.. clips[known].Links, link] };
            else if (TryRead(() => Library.Read(data, GrannyReader.ReadClip)) is { } clip)
                clips.Add(new(names.Add(link.Name), data, clip, [link]));
            else
                broken.Add(link.Name);
        }
        if (missing.Count > 0)
            _problems.Add($"Bez animacji, których gra nie ma: {string.Join(", ", missing.Distinct())}.");
        if (broken.Count > 0)
            _problems.Add($"Bez animacji, których nie da się odczytać: {string.Join(", ", broken.Distinct())}.");
        return clips;
    }

    private static T? TryRead<T>(Func<T?> read) where T : class => SceneReader.TryRead(read);
}

/// <param name="Mesh">Numer siatki w pliku gry.</param>
/// <param name="Index">Numer części w siatce.</param>
/// <param name="Number">Numer części wśród wszystkich, razem z pustymi. Tak gra dobiera materiały.</param>
/// <param name="Material">Numer na liście <see cref="ExchangeSource.Materials"/>.</param>
internal sealed record SourcePart(int Mesh, int Index, int Number, string Name, int Material, MeshPart Content);

/// <param name="Number">Numer na liście materiałów modelu albo -1.</param>
/// <param name="Texture">Plik DDS z kolorem albo null.</param>
internal sealed record SourceMaterial(string Name, int Number, ModelMaterial Look, ResourceFile? Texture);

/// <param name="Links">Obiekty BasicSkelAnim, które używają tego ruchu.</param>
internal sealed record SourceClip(string Name, ResourceFile Data, ClipContent Content, IReadOnlyList<ClipLink> Links);

/// <summary>Obiekt BasicSkelAnim, po którym gra znajduje animację.</summary>
/// <param name="Name">Nazwa z zestawu, na przykład idle00.</param>
internal sealed record ClipLink(string Name, string Path, string? Id);

internal sealed class UniqueNames
{
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);

    public string Add(string name)
    {
        var result = name;
        for (var number = 2; !_used.Add(result); number++)
            result = $"{name}_{number}";
        return result;
    }
}
