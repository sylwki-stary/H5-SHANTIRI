using System.Text;
using System.Text.RegularExpressions;
using Shantiri.Assets.Content;
using Shantiri.Assets.Exchange;
using Shantiri.Assets.Files;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Kits;

/// <summary>
/// Uproszczona kopia modelu z bitwy dla mapy przygody. Mapa rysuje jednostkę osobno dla każdej grupy, więc gra też ma tam prostsze modele. Kopia ma
/// własne ścieżki, a szkielet, materiały i tekstury wspólne z modelem z bitwy.
/// </summary>
internal static partial class MapModel
{
    /// <summary>Ścieżka kopii w grze.</summary>
    public static string FindPath(string model) => $"{FindStem(model)}.(Model).xdb";

    private static string FindStem(string model) => $"{ModelEdits.FolderOf(model)}/{ModelEdits.Clean(Path.GetFileName(model).Split('.')[0])}_mapa";

    /// <param name="library">Spis z modelem, który ma trafić na mapę.</param>
    /// <param name="limit">Najwięcej trójkątów w całej kopii.</param>
    /// <returns>Pliki kopii albo null, gdy model już się w tej liczbie mieści.</returns>
    public static IReadOnlyDictionary<string, byte[]>? Create(ResourceLibrary library, ResourceFile model, int limit)
    {
        var file = library.GetFile(model.Path)!;
        var source = library.ReadObject(file);
        if (source.Find("Geometry") is not { } field || library.ReadObject(field)?.ContentFile is not { } data)
            return null;
        var geometry = library.Read(data, bytes => bytes);
        var content = GeometryReader.Read(geometry);
        if (content.Meshes.Sum(mesh => mesh.Parts.Sum(part => part.Indices.Length / 3)) <= limit)
            return null;
        var vertices = GeometryWriter.ReadVertices(geometry);
        ((int Mesh, int Index) Key, GameVertex[] Vertices, int[] Indices)[] parts =
            [.. from mesh in content.Meshes.Index() from part in mesh.Item.Parts.Index() where part.Item.Indices.Length > 0
                select ((mesh.Index, part.Index), vertices[mesh.Index][part.Index], part.Item.Indices.Select(index => (int)index).ToArray())];
        var simple = MeshSimplifier.Simplify([.. parts.Select(part => (part.Vertices, part.Indices))], limit);
        var changed = parts.Zip(simple, (part, mesh) => (part.Key, Part: new GamePart([.. mesh.Vertices.Select(vertex => part.Vertices[vertex])], mesh.Indices))).ToDictionary(part => part.Key, part => part.Part);

        var stem = FindStem(model.Path);
        var id = ModelEdits.CreateId($"{model.Path}|Geometries|mapa");
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [$"bin/Geometries/{id}"] = GeometryWriter.Write(geometry, changed, []) };
        var text = Open(file);
        if (field.Link is { File: { } other, ObjectId: null })
        {
            var path = $"{stem}.(Geometry).xdb";
            var shared = Open(other);
            new ObjectText(shared, shared.Root).SetValue("uid", id);
            files[path] = Write(shared, path);
            new ObjectText(text, text.Root).SetLink("Geometry", path, "Geometry");
        }
        else if (text.Root.Children.FirstOrDefault(child => child.Name == "Geometry")?.Children.FirstOrDefault(child => child.Name == "Geometry") is { } inline)
            new ObjectText(text, inline).SetValue("uid", id);
        else
            return null;
        files[$"{stem}.(Model).xdb"] = Write(text, $"{stem}.(Model).xdb");
        return files;

        XdbText Open(ResourceFile known) => new(known, library.Read(known, bytes => bytes));

        // Gra szuka obiektu zapisanego w środku po identyfikatorze, więc kopia musi mieć własny.
        byte[] Write(XdbText changedText, string path) => Encoding.Latin1.GetBytes(InlineId().Replace(Encoding.Latin1.GetString(changedText.Write(keepsFolder: false)),
            match => $"id=\"item_{ModelEdits.CreateId($"{path}|{match.Groups[1].Value}").ToLowerInvariant()}\""));
    }

    [GeneratedRegex("\\bid=\"([^\"]*)\"")]
    private static partial Regex InlineId();
}
