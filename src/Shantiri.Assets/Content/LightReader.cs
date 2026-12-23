using Shantiri.Core;

namespace Shantiri.Assets.Content;

/// <summary>Czyta światło sceny z obiektu AmbientLight.</summary>
internal static class LightReader
{
    public static SceneLight Read(string name, ResourceObject source) => source.Type != "AmbientLight"
        ? throw new InvalidDataException("Ten plik nie zawiera światła.")
        : new(name, source.Vector("LightColor"), source.Vector("AmbientColor"), source.Vector("ShadeColor"), source.Vector("IncidentShadowColor"),
            source.Vector("GlossColor"), source.Number("Pitch"), source.Number("Yaw"));
}
