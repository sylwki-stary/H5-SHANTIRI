using System.Numerics;
using System.Text;
using Shantiri.Assets.Content;
using Shantiri.Assets.Files;
using Shantiri.Assets.Kits;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Exchange;

/// <summary>Robi z pliku .glb nowy model dla obiektu mapy: Model, siatkę, materiały i tekstury. Model stoi nieruchomo, bez szkieletu i animacji.</summary>
internal static class ModelBuilder
{
    /// <summary>Tyle trójkątów na mapie nie zwalnia jeszcze gry. To założenie: budynki z gry mają ich do kilku tysięcy.</summary>
    private const int ManyTriangles = 20_000;

    /// <summary>Model, który wisi wyżej niż taka część swojej wysokości, został wzięty z ręki albo z głowy, a nie postawiony na ziemi.</summary>
    private const float MostGap = 0.1f;

    /// <param name="folder">Folder na nowe pliki. Nie może go jeszcze być.</param>
    /// <param name="scale">Wielkość względem pliku.</param>
    /// <returns>Ścieżka obiektu Model.</returns>
    public static string Build(ResourceLibrary library, string path, string folder, string name, float scale, Func<byte[], TextureImage>? decode, Dictionary<string, byte[]> files, List<string> notes)
    {
        var scene = ModelWorkshop.ReadScene(path);
        if (scene.Skins.Count > 0 || scene.Animations.Count > 0)
            notes.Add("Model stoi na mapie nieruchomo, bez szkieletu i animacji z pliku.");
        var posed = Prepare(AssetReader.Pose(scene), scale, notes);
        var (target, blank) = CreateBlank(folder, name);
        var source = new ExchangeSource(library.WithFiles(blank), library.WithFiles(blank).GetFile(target)!, []);
        var importer = new ModelImporter(source, posed, null, decode, new Dictionary<string, int>(), folder: folder);
        if (importer.Notes.Where(note => note.IsProblem).Select(note => note.Text).ToArray() is { Length: > 0 } problems)
            throw new InvalidDataException(string.Join(' ', problems));
        notes.AddRange(importer.Notes.Select(note => note.Text));
        foreach (var (file, content) in blank.Concat(importer.Files))
            files[file] = content;
        return target;
    }

    /// <summary>Dzieli siatki, które nie zmieszczą się w formacie gry, i stawia model na środku pola.</summary>
    private static GltfScene Prepare(GltfScene scene, float scale, List<string> notes)
    {
        var parts = new SceneConverter(scene, null, new Dictionary<string, string>()).Parts.Where(part => part.Indices.Length > 0).ToArray();
        if (parts.Length == 0)
            throw new InvalidDataException("W pliku nie ma żadnej siatki.");
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var vertex in parts.SelectMany(part => part.Vertices))
            (min, max) = (Vector3.Min(min, vertex.Position), Vector3.Max(max, vertex.Position));
        var size = max - min;
        if (!float.IsFinite(size.Length()) || size.Length() <= 0)
            throw new InvalidDataException("Siatka w pliku nie ma wymiarów.");
        // Budynek z Blendera ma środek tam, gdzie go postawił autor. Rzecz wycięta z jednostki leży z boku albo wisi w powietrzu.
        var move = Vector3.Zero;
        if (min.X > 0 || max.X < 0 || min.Y > 0 || max.Y < 0)
            move = new(-(min.X + max.X) / 2, -(min.Y + max.Y) / 2, 0);
        if (min.Z > MostGap * size.Z || max.Z <= 0)
            move.Z = -min.Z;
        if (move != Vector3.Zero)
            notes.Add("Model leżał z boku albo wisiał w powietrzu, więc program postawił go na ziemi na środku.");
        var triangles = parts.Sum(part => part.Indices.Length / 3);
        if (triangles > ManyTriangles)
            notes.Add($"Model ma {triangles:N0} trójkątów. To dużo jak na mapę, więc przy wielu takich obiektach gra może zwolnić.");

        var names = new UniqueNames();
        var (nodes, meshes) = (new List<GltfNode>(), new List<GltfMesh>());
        foreach (var part in parts.SelectMany(AssetReader.Divide))
        {
            var primitive = PartReader.ToPrimitive(part with { Vertices = [.. part.Vertices.Select(vertex => vertex with { Position = (vertex.Position + move) * scale })] }, part.Material);
            nodes.Add(new(names.Add(ModelEdits.Clean(part.Node)), -1, GltfTransform.Identity, meshes.Count));
            meshes.Add(new(nodes[^1].Name, [primitive]));
        }
        return scene with { Nodes = nodes, Meshes = meshes };
    }

    /// <summary>Model bez żadnej siatki. Resztę dopisuje do niego ten sam importer, który zmienia modele z gry.</summary>
    // Pola: H5-Render: docs/engine/05-ndb-classes.md (SModel, SGeometry). Bez AIGeometry gra sama robi do wskazywania pudełko z Size i Center:
    // docs/pseudocode/adventure-object-base.md, VA 004B6F10.
    private static (string Target, Dictionary<string, byte[]> Files) CreateBlank(string folder, string name)
    {
        var (target, geometry) = ($"{folder}/{name}.(Model).xdb", $"{folder}/{name}.(Geometry).xdb");
        var id = ModelEdits.CreateId($"{target}|Geometries");
        return (target, new(StringComparer.OrdinalIgnoreCase)
        {
            [target] = Write($"""
                <?xml version="1.0" encoding="UTF-8"?>
                <Model>
                	<Materials/>
                	<Skeleton/>
                	{ObjectText.CreateLink("Geometry", geometry, "Geometry")}
                	<Animations/>
                	<WindPower>1</WindPower>
                </Model>

                """),
            [geometry] = Write($"""
                <?xml version="1.0" encoding="UTF-8"?>
                <Geometry>
                	<uid>{id}</uid>
                	<Size><x>0</x><y>0</y><z>0</z></Size>
                	<Center><x>0</x><y>0</y><z>0</z></Center>
                	<AIGeometry/>
                	<NumMeshes>0</NumMeshes>
                	<MaterialQuantities/>
                	<MeshNames/>
                	<MeshAnimated/>
                	<MeshWindAffected/>
                </Geometry>

                """),
            [$"bin/Geometries/{id}"] = GeometryWriter.CreateEmpty(),
        });

        static byte[] Write(string text) => Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n"));
    }
}
