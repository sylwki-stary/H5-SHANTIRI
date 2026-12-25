using System.Globalization;
using Shantiri.Assets.Mods;
using Shantiri.Core;

namespace Shantiri.Assets.Database;

/// <summary>
/// Odnośniki jednego pliku XDB z ich miejscami. Miejsce to numery kolejnych elementów od korzenia, a pole, którego w pliku nie ma, jest na końcu
/// zapisane jako +Nazwa.
/// </summary>
internal sealed class FileLinks(XdbText text, Func<string, ResourceFile?> findFile)
{
    public IReadOnlyList<FileLink> Read() => ReadObject(text.Root, "");

    /// <param name="target">Null, gdy miejsce ma być puste.</param>
    public byte[] Replace(string place, ResourceFile? target, string type)
    {
        XmlNode node = text.Root, parent = node;
        var name = "";
        foreach (var part in place.Split('/'))
        {
            parent = node;
            if (part.StartsWith('+'))
            {
                if (node.Children.FirstOrDefault(child => child.Name == part[1..]) is { } added)
                    node = added; // Pole dodała poprzednia zmiana.
                else
                    name = part[1..];
            }
            else
                node = int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < node.Children.Count ? node.Children[number]
                    : throw new InvalidDataException("Tego miejsca nie ma już w pliku.");
        }
        var isNew = name.Length > 0;
        name = isNew ? name : node.Name;
        text.SetChild(parent, isNew ? null : node, target is null ? $"<{name}/>"
            : $"<{name} href=\"/{XdbText.Encode(target.Path)}{(target.Extension == ".xdb" ? $"#xpointer(/{target.ObjectType ?? type})" : "")}\"/>");
        return text.Write(keepsFolder: true);
    }

    private IReadOnlyList<FileLink> ReadObject(XmlNode source, string place)
    {
        var links = new List<FileLink>();
        ReadFields(source, place, "", "");
        foreach (var field in LinkField.All)
            if (field.Type == source.Name && field.List.Length == 0 && !source.Children.Any(child => child.Name == field.Name))
                links.Add(new($"{place}+{field.Name}", field.Name, field.Title, field.Target));
        return links;

        // Elementy tablicy różni numer, a ruchy w zestawie animacji ich nazwa.
        void ReadFields(XmlNode node, string at, string list, string label)
        {
            foreach (var (index, child) in node.Children.Index())
            {
                var number = node != source && child.Name == "Item" ? $"{index + 1}" : label;
                if (ReadLink(source, node, child, $"{at}{index}", list, number) is { } link)
                    links.Add(link);
                else if (child.Children.Count > 0 && string.IsNullOrEmpty(child.Href))
                    ReadFields(child, $"{at}{index}/", node == source ? child.Name : list,
                        child.Children.FirstOrDefault(item => item.Name == "Kind") is { } kind ? XmlNode.Decode(kind.Text).Trim() : number);
            }
        }
    }

    private FileLink? ReadLink(XmlNode source, XmlNode parent, XmlNode node, string place, string list, string label)
    {
        var known = LinkField.Find(source.Name, list, node.Name);
        var title = $"{known?.Title ?? (list.Length > 0 && node.Name == "Item" ? list : node.Name)} {label}".TrimEnd();
        if (ObjectReader.GetInlineType(node) is { } type)
        {
            var index = node.Children.ToList().FindIndex(child => child.Name == type);
            return new(place, node.Name, title, type) { IsInline = true, Links = index < 0 ? [] : ReadObject(node.Children[index], $"{place}/{index}/") };
        }
        if (!string.IsNullOrEmpty(node.Href))
        {
            if (ObjectReader.IsSourcePath(node.Name))
                return null;
            var (path, id, fragment) = text.Split(node.Href);
            if (path.Length == 0)
                return null; // Obiekt z tego samego pliku widać tam, gdzie jest zapisany.
            var file = findFile(path);
            var target = known?.Target ?? ObjectReader.Between(fragment, "xpointer(/", ")") ?? file?.ObjectType;
            // Obiekt ze środka innego pliku można podmienić tylko tam, gdzie wiadomo, co pasuje.
            return new(place, node.Name, node.Name == "DestName" ? "Obraz" : title, id is null || known is not null ? target : null) { Path = file?.Path ?? path, File = file };
        }
        if (node.Name == "uid" && parent == source && ObjectReader.GetBinFolder(source) is { Length: > 0 } folder && Guid.TryParseExact(node.Text.Trim(), "D", out var uid) && uid != Guid.Empty)
        {
            var path = $"bin/{folder}/{uid.ToString("D").ToUpperInvariant()}";
            return new(place, node.Name, "Dane", null) { Path = findFile(path)?.Path ?? path, File = findFile(path) };
        }
        return known is null || node.Children.Count > 0 ? null : new(place, node.Name, title, known.Target);
    }
}
