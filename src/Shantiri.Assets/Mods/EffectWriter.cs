using System.Globalization;
using System.Text;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Mods;

/// <summary>Zapisuje klocki jako jeden plik z obiektem Effect. Każdy klocek jest w środku, więc plik nie zależy od efektów, z których powstał.</summary>
// H5-Render: docs/pseudocode/xdb.md §11 (układ pliku) i §7 (obiekt w środku pliku), VA 00B9CE00 i 00C47F10.
/// <param name="path">Ścieżka pliku. Z nią ten sam efekt zawsze ma takie same identyfikatory, a bez niej są nowe.</param>
internal sealed class EffectWriter(ResourceLibrary library, string? path = null)
{
    // Chroni przed obiektami, które zawierają się w kółko.
    private const int MaxDepth = 32;

    // Gra czyta te pola, ale funkcja tworząca efekt z nich nie korzysta (H5-Render: docs/engine/13a-effect-functions.md §1, VA 00B766D0).
    // Założenie: zostają takie jak w dotychczasowym efekcie animacji, a nowy efekt dostaje wartości z konstruktora silnika.
    // H5-Render: docs/engine/05-ndb-classes.md, SEffect.
    private static readonly (string Name, string Missing)[] WholeEffectFields = [("WindAffected", "false"), ("WindPower", "1"), ("Duration", "2.5")];

    private readonly StringBuilder _text = new();
    private int _inlines;

    /// <param name="old">Dotychczasowy efekt animacji albo null.</param>
    public byte[] Write(IReadOnlyList<EffectPart> parts, ResourceObject? old)
    {
        Line(0, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        Line(0, "<Effect>");
        WriteParts("Instances", EffectPartKind.Particles);
        WriteParts("Lights", EffectPartKind.Light);
        WriteParts("Models", EffectPartKind.Model);
        foreach (var (name, missing) in WholeEffectFields)
            Line(1, $"<{name}>{Escape(old?.Find(name)?.Text is { Length: > 0 } text ? text : missing)}</{name}>");
        Line(0, "</Effect>");
        return Encoding.UTF8.GetBytes(_text.ToString());

        void WriteParts(string list, EffectPartKind kind) =>
            WriteField(1, new(list, "", [.. parts.Where(part => part.Kind == kind).Select(part => new ResourceField("Item", "", []) { Object = Apply(part) })]));
    }

    /// <summary>Obiekt klocka z ustawieniami z projektanta.</summary>
    private static ResourceObject Apply(EffectPart part)
    {
        var (place, rotation) = (part.Place, part.Place.Rotation);
        var changed = new List<ResourceField>
        {
            Group("Position", [("x", place.Position.X), ("y", place.Position.Y), ("z", place.Position.Z)]),
            Group("Rotation", [("x", rotation.X), ("y", rotation.Y), ("z", rotation.Z), ("w", rotation.W)]),
            Number("Scale", place.Scale),
        };
        // Model efektu nie ma pola z prędkością. H5-Render: docs/engine/05-ndb-classes.md, SModelInstance.
        if (part.Kind != EffectPartKind.Model)
            changed.Add(Number("Speed", part.Speed));
        // Światło zna tylko numer kości EffectN. Pozostałym wystarcza nazwa. H5-Render: docs/pseudocode/attachments.md §1, VA 00B721A0.
        if (part.Kind == EffectPartKind.Light)
            changed.Add(new("GlueToBone", place.Bone.Length > 0 ? place.Bone["Effect".Length..] : "0", []));
        else
            changed.AddRange([new("GlueToBone", "0", []), new("GlueToNamedBone", place.Bone, [])]);
        return part.Source with { Fields = [.. part.Source.Fields.Where(field => changed.All(item => item.Name != field.Name)), .. changed] };

        static ResourceField Group(string name, (string Name, float Value)[] values) => new(name, "", [.. values.Select(value => Number(value.Name, value.Value))]);

        static ResourceField Number(string name, float value) => new(name, value.ToString("R", CultureInfo.InvariantCulture), []);
    }

    private void WriteField(int depth, ResourceField field)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("Klocek efektu zawiera obiekty zagnieżdżone w kółko.");
        if (Database.ObjectReader.IsSourcePath(field.Name))
            return; // Gra nie ma takich pól.
        if (FindInline(field) is { } inline)
        {
            Line(depth, $"<{field.Name} href=\"#n:inline({inline.Type})\" id=\"item_{CreateId()}\">");
            Line(depth + 1, $"<{inline.Type}>");
            foreach (var child in inline.Fields)
                WriteField(depth + 2, child);
            Line(depth + 1, $"</{inline.Type}>");
        }
        else if (field.Link is { } link && field.Name != "uid")
        {
            Line(depth, $"<{field.Name} href=\"/{link.Path}{link.Fragment}\"/>");
            return;
        }
        else if (field.Fields.Count > 0)
        {
            Line(depth, $"<{field.Name}>");
            foreach (var child in field.Fields)
                WriteField(depth + 1, child);
        }
        else
        {
            // Czytnik zamienia identyfikator na ścieżkę w bin, a w pliku ma być sam identyfikator.
            var text = field.Link?.Path is { } bin ? bin[(bin.LastIndexOf('/') + 1)..] : field.Text;
            Line(depth, text.Length == 0 ? $"<{field.Name}/>" : $"<{field.Name}>{Escape(text)}</{field.Name}>");
            return;
        }
        Line(depth, $"</{field.Name}>");
    }

    private string CreateId() => path is null ? Guid.NewGuid().ToString("D").ToUpperInvariant() : Exchange.ModelEdits.CreateId($"{path}|{_inlines++}");

    // Przy odczycie w tle gra szuka obiektu o identyfikatorze tylko w pliku, który właśnie czyta (H5-Render: docs/pseudocode/xdb.md §7,
    // VA 009D45A0), dlatego taki obiekt trafia w całości do nowego pliku.
    private ResourceObject? FindInline(ResourceField field) => field.Object
        ?? (field.Link is { ObjectId: { } id, IsMissing: false } link && library.GetFile(link.Path) is { } file ? library.ReadObject(file, id) : null);

    private void Line(int depth, string text) => _text.Append('\t', depth).Append(text).Append("\r\n");

    // H5-Render: docs/pseudocode/xdb.md §11, Esc, VA 0046E470.
    internal static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
}
