using System.Numerics;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Składa model z siatki, szkieletu, materiałów i tekstur. Zbiera przy tym wszystko, czego podgląd nie pokaże tak, jak gra.</summary>
/// <param name="isOnMap">Modele staną na mapie, więc mają grunt, na którym się ułożą.</param>
internal sealed class ModelReader(ResourceLibrary library, bool isOnMap = false)
{
    // Część z tym jednym materiałem jest w grze kawałkiem gruntu. H5-Render: docs/engine/14a-terrain-functions.md §8, VA 009D9010
    private const string GroundMaterial = "_(Material)/dev/Test/Malkovsky/CragTerrain.(Material).xdb";

    // Postać wskazuje model, a egzemplarz modelu z mapy jeszcze jeden. Granica chroni przed odwołaniami w kółko.
    private const int MaxDepth = 4;
    private const int NamesShown = 3;

    private readonly Dictionary<string, ModelTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModelMaterial> _materials = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _problems = [];

    public IReadOnlyList<string> Problems => DescribeProblems();

    /// <param name="name">Nazwa pliku, w którym jest obiekt.</param>
    /// <param name="allowsEmpty">Przyjmuje też model bez żadnej siatki. Gra trzyma takie po to, żeby obiekt miał sam efekt.</param>
    public ModelContent? Read(string name, ResourceObject source, bool allowsEmpty = false)
    {
        for (var step = 0; step < MaxDepth; step++)
        {
            // Gra ma też modele, w których pole siatki jest puste.
            if (source.Type == "Model" && !IsSet(source.Find("Geometry")))
                return allowsEmpty ? new(name, [], default, default, []) : throw new InvalidDataException("Ten model jest pusty, bo nie wskazuje siatki.");
            var geometry = source.Type switch
            {
                "Geometry" => source,
                "Model" => library.ReadObject(source.Find("Geometry")) ?? throw new InvalidDataException("Gra nie ma siatki tego modelu."),
                _ => null,
            };
            if (geometry?.Find("NumMeshes") is { Text: "0" })
                return allowsEmpty ? new(name, [], default, default, [])
                    : throw new InvalidDataException("Ten model jest pusty. Gra używa takich w obiektach, które pokazują sam efekt.");
            if (source.Type == "Geometry")
                return Read(name, source, null, null);
            if (geometry is not null)
                return Read(name, geometry, source.Items("Materials"), ReadSkeleton(source));
            if (source.Find("Model") is not { } field || library.ReadObject(field) is not { } next)
                return null;
            (name, source) = (field.Link?.File?.Name ?? name, next);
        }
        return null;
    }

    /// <param name="materials">Null, gdy podgląd pokazuje samą siatkę.</param>
    // Część, dla której zabrakło materiału, dostaje w grze domyślny. Gdy opis siatki nie ma listy MaterialQuantities, części biorą kolejne
    // materiały, a ostatni się powtarza, ale nie ma wtedy ani domyślnego materiału, ani falowania.
    // H5-Render: docs/engine/08-parts.md §1, VA 00B78C90
    private ModelContent Read(string name, ResourceObject geometry, IReadOnlyList<ResourceField>? materials, SkeletonContent? skeleton)
    {
        if (geometry.ContentFile is not { } file)
            throw new InvalidDataException("Gra nie ma pliku z danymi siatki.");
        var meshes = library.Read(file, GeometryReader.Read).Meshes;
        if (meshes.All(mesh => mesh.Parts.All(part => part.Indices.Length == 0)))
            throw new InvalidDataException("Ten model jest pusty, bo jego siatka nie ma żadnych trójkątów.");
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
            var isInWind = quantities.Count > 0 && i < wind.Count && FieldValues.IsTrue(wind[i].Text);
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
                var used = quantities.Count > 0 ? number : Math.Min(number, (materials?.Count ?? 0) - 1);
                if (!ready.TryGetValue(used, out var material))
                    ready.Add(used, material = used >= 0 && used < materials?.Count ? ReadMaterial(materials[used], used)
                        : quantities.Count > 0 && materials is not null ? MissingMaterial : PlainMaterial);
                if (quantities.Count == 0 && material == MissingMaterial)
                {
                    // Puste miejsce albo brakujący plik. H5-Render: docs/pseudocode/render.md §7, VA 00B78C90 (osobna pętla bez liczników)
                    Report("Model nie ma listy MaterialQuantities, więc części bez materiału gra nie rysuje. Tutaj są szare");
                    material = PlainMaterial;
                }
                if (materials is not null && quantities.Count == 0 && materials.Count == 0)
                    // Podgląd pokazuje taką część, żeby było co oglądać.
                    Report("Model nie podaje żadnego materiału i nie ma listy MaterialQuantities, więc gra nie rysuje jego części. Tutaj są szare");
                else if (materials is { Count: > 0 } && used >= materials.Count)
                    Report("Model ma mniej materiałów niż części, więc ostatnie części są ciemnoczerwone, tak jak w grze");
                if (meshes[i].Parts[part] is { Indices.Length: > 0 } mesh)
                    parts.Add(new(isRigid ? mesh with { Skin = [] } : mesh, isInWind ? PutInWind(material) : material) { MeshName = i < names.Count ? names[i].Text : "" });
            }
        }
        if (parts.Count == 0)
            throw new InvalidDataException("Siatka nie ma żadnych trójkątów.");

        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in parts.SelectMany(part => part.Mesh.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        return new(name, parts, min, max, DescribeProblems()) { Skeleton = skeleton };
    }

    // Na wietrze ta sama liczba steruje tempem kołysania, a nie obrotem tekstury. Kołyszą się tylko zwykłe materiały.
    // H5-Render: docs/engine/09b-material-setup.md §4, VA 00896EB0 (kategorie 105 i 108)
    private static ModelMaterial PutInWind(ModelMaterial material) =>
        material is { Kind: MaterialKind.Generic, Alpha: MaterialAlpha.Transparent } or { Kind: MaterialKind.Generic, Gloss: null, Detail: null, Bump: null }
            ? material with { Spin = 0, WindSpeed = material.Spin + 1 }
            : material with { Spin = 0 };

    // Bez szkieletu model stoi tu w pozie z siatki. Gra nie tworzy wtedy ruchomych części modelu, który ma animacje.
    // H5-Render: docs/engine/03f-missing-files.md, VA 00892F70; docs/pseudocode/skinned-model.md §1, VA 009DC210
    private SkeletonContent? ReadSkeleton(ResourceObject model)
    {
        var field = model.Find("Skeleton");
        if (!IsSet(field))
            return null;
        try
        {
            if (library.ReadObject(field) is { } source)
            {
                if (source.ContentFile is { } file)
                    return library.Read(file, GrannyReader.ReadSkeleton);
                Report("Gra nie ma pliku ze szkieletem, więc animowany model nie ma w niej ruchomych części. Tutaj stoją nieruchomo");
                return null;
            }
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            // Zgłasza to wiersz niżej.
        }
        Report("Nie odczytano szkieletu. Jeśli brakuje go też w grze, animowany model nie ma tam ruchomych części. Tutaj stoją nieruchomo");
        return null;
    }

    /// <summary>Materiał, który gra podstawia w miejsce brakującego: ciemnoczerwony.</summary>
    // H5-Render: docs/engine/08c-geometry-helpers.md, VA 00B720C0
    public static ModelMaterial MissingMaterial { get; } = new() { Color = new(0.8f, 0, 0) };

    /// <summary>Szary materiał programu: dla samej siatki, bez modelu, i dla części, której gra nie rysuje.</summary>
    public static ModelMaterial PlainMaterial { get; } = new() { Color = new(0.8f) };

    /// <summary>Czyta każdy materiał raz, bo na mapie używa go wiele modeli.</summary>
    public ModelMaterial ReadMaterial(ResourceField field, int index = 0)
    {
        if (field.Link is not { } link)
            return CreateMaterial(field, index);
        var key = $"{link.Path}#{link.ObjectId}";
        if (!_materials.TryGetValue(key, out var material))
            _materials.Add(key, material = CreateMaterial(field, index) with { IsGround = link.Path.Equals(GroundMaterial, StringComparison.OrdinalIgnoreCase) });
        return material;
    }

    // H5-Render: docs/pseudocode/materials.md, VA 00898E10
    private ModelMaterial CreateMaterial(ResourceField field, int index)
    {
        var name = field.Link is { Path: var path } ? path[(path.LastIndexOf('/') + 1)..] : $"materiał {index + 1}";
        if (!IsSet(field))
        {
            Report("Model nie podaje materiału", name);
            return MissingMaterial;
        }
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
            Report("Brakuje materiału", name);
            return MissingMaterial;
        }

        // Nieznany tekst gra czyta jak M_GENERIC. H5-Render: docs/pseudocode/materials.md, VA 00C76410
        var kind = source.Text("Effect") switch
        {
            "M_CLOUDS_H5" => MaterialKind.Clouds,
            "M_SIMPLE_SKY" or "M_VIRTUAL_SKY" => MaterialKind.Sky,
            "M_WATER" => MaterialKind.Water,
            "M_ANIM_WATER" => MaterialKind.AnimatedWater,
            "M_REFLECT_WATER" => MaterialKind.ReflectingWater,
            "M_SURF" => MaterialKind.Surf,
            "M_TERRAIN" => MaterialKind.Terrain,
            "M_TRACKS" => MaterialKind.Tracks,
            _ => MaterialKind.Generic,
        };
        var isGeneric = kind == MaterialKind.Generic;
        var number = source.Number("FloatParam");
        var alpha = source.Text("AlphaMode") switch
        {
            "AM_OVERLAY" => MaterialAlpha.Overlay,
            "AM_OVERLAY_ZWRITE" => MaterialAlpha.OverlayWithDepth,
            "AM_TRANSPARENT" => MaterialAlpha.Transparent,
            "AM_ALPHA_TEST" => MaterialAlpha.Test,
            "AM_DECAL" => MaterialAlpha.Decal,
            _ => MaterialAlpha.Opaque,
        };
        // Materiał specjalny czyta tylko część pól, a resztę pliku gra pomija. H5-Render: docs/pseudocode/water-sky.md §1, VA 00898FFC
        var hasBump = kind is not (MaterialKind.Sky or MaterialKind.Clouds or MaterialKind.Tracks);
        var castsShadow = isGeneric ? alpha is not (MaterialAlpha.Overlay or MaterialAlpha.Decal) : kind is MaterialKind.Terrain or MaterialKind.Clouds;
        var liesOnGround = kind is MaterialKind.Generic or MaterialKind.AnimatedWater or MaterialKind.Clouds && source.Flag("ProjectOnTerrain");
        if (liesOnGround && !isOnMap)
            Report("Materiał układa się w grze na terenie", name);
        if (kind == MaterialKind.Tracks)
            Report("Badania nie mówią, jak wierzchołki rozjaśniają ślady, więc widać samą teksturę", name);
        if (kind == MaterialKind.ReflectingWater && source.Number("DielMirror") <= 0)
            Report("DielMirror wynosi 0, więc w grze z włączonym odbiciem wody tej tafli nie widać. Tutaj jest bez odbicia", name);

        var texture = ReadTexture(source, "Texture", name);
        return new()
        {
            Texture = texture,
            // Uszkodzony plik zostaje bez obrazu zastępczego, bo nie wiadomo, co pokazałaby z niego gra.
            IsTextureMissing = texture is null && source.Find("Texture") is { } picture && IsSet(picture) && (picture.Link is { IsMissing: true } || IsImageMissing(picture)),
            Bump = hasBump ? ReadTexture(source, "Bump", name) : null,
            Gloss = isGeneric ? ReadTexture(source, "Gloss", name) : null,
            Detail = isGeneric ? ReadTexture(source, "DetailTexture", name) : null,
            SpecFactor = isGeneric ? source.Number("SpecFactor") : 0,
            DetailScale = source.Number("DetailScale", 5),
            Mirror = isGeneric ? ReadTexture(source, "Mirror", name) : null,
            MetalMirror = source.Number("MetalMirror"),
            DielMirror = source.Number("DielMirror"),
            // Inne rodzaje niż zwykły leżą w kolejce jak materiał nakładany, bez względu na AlphaMode.
            // H5-Render: docs/pseudocode/water-sky.md §1, §3–§7 i §9; obrót tekstury: docs/pseudocode/shaders.md §6
            Kind = kind,
            Alpha = isGeneric ? alpha : MaterialAlpha.Overlay,
            Spin = isGeneric ? number : 0,
            Scroll = kind == MaterialKind.Clouds ? number * 1000 / 1024 : 0,
            IsVirtualSky = source.Text("Effect") == "M_VIRTUAL_SKY",
            Zoom = kind == MaterialKind.Sky && number > 1.1920929e-7f ? number : 1,
            WaterLevel = kind == MaterialKind.ReflectingWater ? number : 0,
            UsesVertexAlpha = kind is MaterialKind.Water or MaterialKind.AnimatedWater or MaterialKind.ReflectingWater or MaterialKind.Surf or MaterialKind.Terrain,
            // Z materiałów specjalnych pole CastShadow czytają tylko grunt i chmury. Założenie: pozostałe rodzaje cienia nie rzucają.
            CastsShadow = castsShadow && source.Flag("CastShadow", true),
            IsDynamic = isGeneric && source.Text("DynamicMode") == "DM_FORCE_DYNAMIC",
            LiesOnGround = liesOnGround,
            IsAdditive = source.Flag("AddPlaced"),
            IsTwoSided = isGeneric && source.Flag("Is2Sided"),
            IsSelfLit = isGeneric && source.Text("LightingMode") == "L_SELFILLUM",
            IsInFog = source.Flag("AffectedByFog", true),
            Translucency = isGeneric ? source.Vector("TranslucentColor") : default,
            Priority = (int)source.Number("Priority"),
        };
    }

    private ModelTexture? ReadTexture(ResourceObject material, string fieldName, string materialName)
    {
        var field = material.Find(fieldName);
        if (field is null || !IsSet(field))
            return null;
        var key = field.Link is { } link ? $"{link.Path}#{link.ObjectId}" : $"{materialName}#{fieldName}";
        if (_textures.TryGetValue(key, out var known))
            return known;

        var texture = ReadTexture(library, field);
        if (texture is null)
            Report(IsImageMissing(field) ? "Gra nie ma obrazu tekstury" : "Nie odczytano tekstury", $"{materialName}, pole {fieldName}");
        _textures.Add(key, texture);
        return texture;
    }

    /// <summary>Czy opis tekstury jest w grze, a nie ma pliku z jej obrazem. Kilka starych opisów nie podaje nawet jego nazwy.</summary>
    private bool IsImageMissing(ResourceField field)
    {
        try
        {
            return library.ReadObject(field) is { ContentFile: null };
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            return false;
        }
    }

    private static bool IsSet(ResourceField? field) => field is { Object: not null } or { Link: not null };

    /// <summary>Null, gdy tekstury brakuje albo jest uszkodzona. Szczegóły pokazuje sama tekstura w przeglądarce.</summary>
    public static ModelTexture? ReadTexture(ResourceLibrary library, ResourceField field)
    {
        try
        {
            if (library.ReadObject(field) is not { ContentFile: { } file } source)
                return null;
            // H5-Render: docs/pseudocode/shaders.md, VA 00A9D0D0
            var wrap = source.Text("AddrType");
            return new(library.Read(file, DdsReader.ReadLevels), wrap is "WRAP" or "WRAP_X", wrap is "WRAP" or "WRAP_Y");
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            return null;
        }
    }

    /// <summary>Materiał smugi za bronią. Smuga gaśnie kryciem wierzchołków i nie rzuca cienia.</summary>
    /// <param name="problems">Dostaje to, czego nie udało się odczytać.</param>
    public ModelMaterial ReadTrailMaterial(ResourceField field, ICollection<string> problems)
    {
        var material = ReadMaterial(field, 0);
        foreach (var problem in DescribeProblems())
            problems.Add(problem);
        return material with { UsesVertexAlpha = true, CastsShadow = false };
    }

    private string[] DescribeProblems() => [.. _problems.Select(problem => problem.Value.Count == 0 ? $"{problem.Key}."
        : $"{problem.Key}: {string.Join(", ", problem.Value.Take(NamesShown))}"
            + (problem.Value.Count > NamesShown ? $" i jeszcze {problem.Value.Count - NamesShown}." : "."))];

    private void Report(string problem, string? name = null)
    {
        if (!_problems.TryGetValue(problem, out var names))
            _problems.Add(problem, names = []);
        if (name is not null && !names.Contains(name))
            names.Add(name);
    }

    private static bool IsReadProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;
}
