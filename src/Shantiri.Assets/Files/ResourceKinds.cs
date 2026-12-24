using System.Text.RegularExpressions;
using Shantiri.Core;

namespace Shantiri.Assets.Files;

/// <summary>
/// Rozpoznaje rodzaj zasobu po typie obiektu XDB albo, zanim plik zostanie odczytany, po nazwie. Dane gry podają w niej typ
/// w nawiasie: w nazwie pliku, np. Obelisk.(Model).xdb, albo folderu, np. _(AmbientLight).
/// </summary>
internal static partial class ResourceKinds
{
    private static readonly Dictionary<string, ResourceKind> ByType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Character"] = ResourceKind.Character,
        ["Creature"] = ResourceKind.Character,
        ["CreatureVisual"] = ResourceKind.Character,
        ["Model"] = ResourceKind.Model,
        ["ModelInstance"] = ResourceKind.Model,
        ["Geometry"] = ResourceKind.Geometry,
        ["AIGeometry"] = ResourceKind.Geometry,
        ["Texture"] = ResourceKind.Texture,
        ["CubeTexture"] = ResourceKind.Texture,
        ["Material"] = ResourceKind.Material,
        ["Skeleton"] = ResourceKind.Skeleton,
        ["BasicSkelAnim"] = ResourceKind.Animation,
        ["AnimSet"] = ResourceKind.Animation,
        ["Effect"] = ResourceKind.Effect,
        ["Particle"] = ResourceKind.Particles,
        ["ParticleInstance"] = ResourceKind.Particles,
        ["LightInstance"] = ResourceKind.Light,
        ["AmbientLight"] = ResourceKind.Light,
        ["AnimLight"] = ResourceKind.Light,
        ["SunFlares"] = ResourceKind.Light,
        ["Sound"] = ResourceKind.Sound,
        ["SoundEffect"] = ResourceKind.Sound,
        ["SoundInstance"] = ResourceKind.Sound,
        ["Music"] = ResourceKind.Sound,
    };

    // Pliki BIN nie mają typu w nazwie, za to leżą w osobnych katalogach (H5-Render: docs/engine, rozdziały 6, 7 i 13, oraz docs/pseudocode/sound.md).
    private static readonly Dictionary<string, ResourceKind> ByBinFolder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Geometries"] = ResourceKind.Geometry,
        ["AIGeometries"] = ResourceKind.Geometry,
        ["Skeletons"] = ResourceKind.Skeleton,
        ["Animations"] = ResourceKind.Animation,
        ["Effects"] = ResourceKind.Particles,
        ["Lights"] = ResourceKind.Light,
        ["Sounds"] = ResourceKind.Sound,
        ["SoundsLoc"] = ResourceKind.Sound,
    };

    public static ResourceKind FromPath(string path)
    {
        if (path.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
            && ByBinFolder.TryGetValue(path.Split('/')[1], out var bin))
            return bin;

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xdb" => FromXdbName(path),
            ".dds" or ".tga" => ResourceKind.Texture,
            ".ogg" or ".wav" or ".mp3" => ResourceKind.Sound,
            ".txt" => ResourceKind.Text,
            ".lua" => ResourceKind.Script,
            _ => ResourceKind.Other,
        };
    }

    public static ResourceKind FromType(string type) =>
        ByType.TryGetValue(type, out var kind) ? kind
        : type.StartsWith("Window", StringComparison.OrdinalIgnoreCase) ? ResourceKind.Interface
        : ResourceKind.Data;

    private static ResourceKind FromXdbName(string path) =>
        TypeInName().Match(path) is { Success: true } match ? FromType(match.Groups[1].Value) : ResourceKind.Data;

    // Od prawej, bo typ w nazwie pliku jest ważniejszy niż typ folderu.
    [GeneratedRegex(@"(?:(?<=/|^)_|\.)\((\w+)\)(?=/|\.xdb$)", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)]
    private static partial Regex TypeInName();
}
