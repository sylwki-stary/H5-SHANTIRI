using System.Numerics;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Składa model z siatki, szkieletu, materiałów i tekstur. Zbiera przy tym wszystko, czego podgląd nie pokaże tak, jak gra.</summary>
internal sealed class ModelReader(ResourceLibrary library)
{
    // Postać wskazuje model, a egzemplarz modelu z mapy jeszcze jeden. Granica chroni przed odwołaniami w kółko.
    private const int MaxDepth = 4;
    private const int NamesShown = 3;

    private readonly Dictionary<string, ModelTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _problems = [];

    /// <param name="name">Nazwa pliku, w którym jest obiekt.</param>
    public ModelContent? Read(string name, ResourceObject source)
    {
        for (var step = 0; step < MaxDepth; step++)
        {
            if (source.Type == "Geometry")
                return Read(name, source, [], null);
            if (source.Type == "Model")
                return library.ReadObject(source.Find("Geometry")) is { } geometry
                    ? Read(name, geometry, source.Items("Materials"), ReadSkeleton(source))
                    : throw new InvalidDataException("Model nie ma siatki.");
            if (source.Find("Model") is not { } field || library.ReadObject(field) is not { } next)
                return null;
            (name, source) = (field.Link?.File?.Name ?? name, next);
        }
        return null;
    }

    // H5-Render: docs/engine/08-parts.md, VA 00B78C90
    private ModelContent Read(string name, ResourceObject geometry, IReadOnlyList<ResourceField> materials, SkeletonContent? skeleton)
    {
        if (geometry.ContentFile is not { } file)
            throw new InvalidDataException("Gra nie ma pliku z danymi siatki.");
        var meshes = library.Read(file, GeometryReader.Read).Meshes;
        var count = (int)geometry.Number("NumMeshes");
        if (count != meshes.Count)
            Report($"Opis siatki podaje {count} siatek, a plik ma {meshes.Count}");
        var (quantities, wind) = (geometry.Items("MaterialQuantities"), geometry.Items("MeshWindAffected"));
        var (names, animated) = (geometry.Items("MeshNames"), geometry.Items("MeshAnimated"));

        var ready = new Dictionary<int, ModelMaterial>();
        var parts = new List<ModelPart>();
        var number = 0;
        for (var i = 0; i < Math.Min(count, meshes.Count); i++)
        {
            var isInWind = i < wind.Count && FieldValues.IsTrue(wind[i].Text);
            if (isInWind)
                Report("Kołysanie na wietrze nie jest jeszcze pokazane");
            // Wiele postaci ma tę listę pustą, a w grze się ruszają. Dlatego bez wpisu decyduje to, czy siatka ma kości.
            // To założenie: badania nie podają, co gra robi z krótszą listą.
            var isRigid = i < animated.Count && !FieldValues.IsTrue(animated[i].Text);
            var quantity = quantities.Count == 0 ? 1 : i < quantities.Count ? (int)FieldValues.ToNumber(quantities[i]) : 0;
            for (var part = 0; part < quantity; part++, number++)
            {
                if (part >= meshes[i].Parts.Count)
                {
                    Report("Opis siatki wymienia części, których nie ma w pliku");
                    continue;
                }
                var used = Math.Min(number, materials.Count - 1);
                if (!ready.TryGetValue(used, out var material))
                    ready.Add(used, material = used < 0 ? DefaultMaterial : ReadMaterial(materials[used], used));
                if (meshes[i].Parts[part] is { Indices.Length: > 0 } mesh)
                    // Na wietrze ta sama liczba steruje kołysaniem, a nie obrotem tekstury.
                    parts.Add(new(isRigid ? mesh with { Skin = [] } : mesh, isInWind ? material with { Spin = 0 } : material) { MeshName = i < names.Count ? names[i].Text : "" });
            }
        }
        if (parts.Count == 0)
            throw new InvalidDataException("Siatka nie ma żadnych trójkątów.");

        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in parts.SelectMany(part => part.Mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        return new(name, parts, min, max, [.. _problems.Select(problem => problem.Value.Count == 0 ? $"{problem.Key}."
            : $"{problem.Key}: {string.Join(", ", problem.Value.Take(NamesShown))}"
                + (problem.Value.Count > NamesShown ? $" i jeszcze {problem.Value.Count - NamesShown}." : "."))])
        { Skeleton = skeleton };
    }

    // Bez szkieletu model stoi w pozie z siatki. H5-Render: docs/pseudocode/skinned-model.md §1, VA 009DC210
    private SkeletonContent? ReadSkeleton(ResourceObject model)
    {
        var field = model.Find("Skeleton");
        if (field is not { Object: not null } and not { Link: not null })
            return null;
        try
        {
            if (library.ReadObject(field) is { ContentFile: { } file })
                return library.Read(file, GrannyReader.ReadSkeleton);
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            // Zgłasza to wiersz niżej.
        }
        Report("Nie odczytano szkieletu, więc model się nie porusza");
        return null;
    }

    // H5-Render: docs/engine/08c-geometry-helpers.md, VA 00B720C0
    private static ModelMaterial DefaultMaterial => new() { Color = new(0.8f) };

    // H5-Render: docs/pseudocode/materials.md, VA 00898E10
    private ModelMaterial ReadMaterial(ResourceField field, int index)
    {
        var name = field.Link is { Path: var path } ? path[(path.LastIndexOf('/') + 1)..] : $"materiał {index + 1}";
        ResourceObject? source;
        try
        {
            source = library.ReadObject(field);
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            source = null;
        }
        if (source is null)
        {
            Report("Brakuje materiału, więc część jest szara", name);
            return DefaultMaterial;
        }

        var effect = source.Text("Effect");
        var isClouds = effect == "M_CLOUDS_H5";
        var isGeneric = effect is "" or "M_GENERIC";
        if (!isGeneric && !isClouds)
            Report($"Efekt {effect} nie jest obsługiwany, więc materiał wygląda jak zwykły", name);
        if (source.Number("MetalMirror") != 0 || source.Number("DielMirror") != 0)
            Report("Odbicie otoczenia nie jest jeszcze pokazane", name);
        if (source.Flag("ProjectOnTerrain"))
            Report("Materiał układa się w grze na terenie", name);

        return new()
        {
            Texture = ReadTexture(source, "Texture", name),
            Bump = ReadTexture(source, "Bump", name),
            Gloss = ReadTexture(source, "Gloss", name),
            Detail = ReadTexture(source, "DetailTexture", name),
            SpecFactor = source.Number("SpecFactor"),
            DetailScale = source.Number("DetailScale", 5),
            // Chmury leżą w kolejce jak materiał nakładany, bez względu na AlphaMode.
            // H5-Render: docs/pseudocode/water-sky.md §1 i §7, VA 0089A790 i 00897C30; obrót tekstury: docs/pseudocode/shaders.md §6
            IsClouds = isClouds,
            Scroll = isClouds ? source.Number("FloatParam") * 1000 / 1024 : 0,
            Spin = isGeneric ? source.Number("FloatParam") : 0,
            Alpha = isClouds ? MaterialAlpha.Overlay : source.Text("AlphaMode") switch
            {
                "AM_OVERLAY" => MaterialAlpha.Overlay,
                "AM_OVERLAY_ZWRITE" => MaterialAlpha.OverlayWithDepth,
                "AM_TRANSPARENT" => MaterialAlpha.Transparent,
                "AM_ALPHA_TEST" => MaterialAlpha.Test,
                "AM_DECAL" => MaterialAlpha.Decal,
                _ => MaterialAlpha.Opaque,
            },
            IsAdditive = source.Flag("AddPlaced"),
            IsTwoSided = source.Flag("Is2Sided"),
            IsSelfLit = source.Text("LightingMode") == "L_SELFILLUM",
            Translucency = source.Vector("TranslucentColor"),
            Priority = (int)source.Number("Priority"),
        };
    }

    private ModelTexture? ReadTexture(ResourceObject material, string fieldName, string materialName)
    {
        var field = material.Find(fieldName);
        if (field is not { Object: not null } and not { Link: not null })
            return null;
        var key = field.Link is { } link ? $"{link.Path}#{link.ObjectId}" : $"{materialName}#{fieldName}";
        if (_textures.TryGetValue(key, out var known))
            return known;

        ModelTexture? texture = null;
        try
        {
            if (library.ReadObject(field) is { ContentFile: { } file } source)
            {
                // H5-Render: docs/pseudocode/shaders.md, VA 00A9D0D0
                var wrap = source.Text("AddrType");
                texture = new(library.Read(file, DdsReader.ReadLevels), wrap is "WRAP" or "WRAP_X", wrap is "WRAP" or "WRAP_Y");
            }
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            // Brak i uszkodzenie wyglądają tak samo: zgłasza je wiersz niżej, a szczegóły pokazuje zaznaczona tekstura.
        }
        if (texture is null)
            Report("Nie odczytano tekstury", $"{materialName}, pole {fieldName}");
        _textures.Add(key, texture);
        return texture;
    }

    private void Report(string problem, string? name = null)
    {
        if (!_problems.TryGetValue(problem, out var names))
            _problems.Add(problem, names = []);
        if (name is not null && !names.Contains(name))
            names.Add(name);
    }

    private static bool IsReadProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
