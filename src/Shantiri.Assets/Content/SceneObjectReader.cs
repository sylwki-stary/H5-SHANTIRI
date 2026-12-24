using System.Globalization;
using Shantiri.Assets.Files;
using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Opisuje wskazany obiekt mapy albo sceny.</summary>
internal sealed class SceneObjectReader(ResourceLibrary library)
{
    public SceneObjectFacts Read(SceneObject source)
    {
        var item = SceneReader.TryRead(() => library.ReadObject(source.Entry));
        var isPlaced = item?.Find("Pos") is not null;
        // Obiekt mapy ma swoje miejsce i stan, a nazwę i wygląd bierze ze wspólnego opisu.
        var description = isPlaced && item!.Find("Shared") is { } field && SceneReader.IsSet(field) ? field : source.Entry;
        var shared = description == source.Entry ? item : SceneReader.TryRead(() => library.ReadObject(description));
        List<string> facts = [$"{item?.Type ?? "Nieodczytany obiekt"}, numer {source.Number} na liście"];
        if (isPlaced)
        {
            var place = item!.Vector("Pos");
            facts.Add(string.Create(CultureInfo.InvariantCulture, $"pole {place.X:0.##}, {place.Y:0.##}"));
            if (ObjectLook.FindOwner(item!) is > 0 and var owner)
                facts.Add($"gracz {owner}");
        }
        return new(FindName(item) ?? FindName(shared) ?? SceneReader.FileOf(description), string.Join(", ", facts), description.Link?.File);
    }

    // Nazwa to pierwszy z tekstów obiektu, a bohater ma ją w osobnym polu.
    // H5-Render: docs/pseudocode/adventure-buildings.md, VA 00CE14D0. Pole bohatera sprawdzone na plikach z gry.
    private string? FindName(ResourceObject? source)
    {
        if (source is null)
            return null;
        ResourceField?[] fields = [source.Find("NameFileRef"), source.Find("Editable") is { } hero ? SceneReader.Part(hero, "NameFileRef") : null, source.Items("messagesFileRef").FirstOrDefault()];
        return fields.Select(ReadText).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
    }

    private string? ReadText(ResourceField? field) => field?.Link?.File is { Extension: ".txt" } file
        ? (SceneReader.TryRead(() => library.ReadContent(file, 0)) as TextContent)?.Text.Trim() : null;
}
