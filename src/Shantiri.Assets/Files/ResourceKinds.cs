using System.Text.RegularExpressions;
using Shantiri.Core;

namespace Shantiri.Assets.Files;

/// <summary>
/// Rozpoznaje rodzaj zasobu po nazwie. Dane gry podają typ XDB w nawiasie: w nazwie pliku, np. Obelisk.(Model).xdb,
/// albo folderu, np. _(AmbientLight). Pewny typ da dopiero odczyt XDB z etapu 3b.
/// </summary>
internal static partial class ResourceKinds
{
    private static readonly Dictionary<string, ResourceKind> ByType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Model"] = ResourceKind.Model,
        ["ModelInstance"] = ResourceKind.Model,
        ["Geometry"] = ResourceKind.Geometry,
        ["AIGeometry"] = ResourceKind.Geometry,
        ["Texture"] = ResourceKind.Texture,
        ["Material"] = ResourceKind.Material,
        ["Skeleton"] = ResourceKind.Skeleton,
        ["BasicSkelAnim"] = ResourceKind.Animation,
        ["AnimSet"] = ResourceKind.Animation,
        ["Effect"] = ResourceKind.Effect,
        ["Particle"] = ResourceKind.Particles,
        ["ParticleInstance"] = ResourceKind.Particles,
        ["LightInstance"] = ResourceKind.Light,
        ["AmbientLight"] = ResourceKind.Light,
        ["SunFlares"] = ResourceKind.Light,
    };

    // Pliki BIN nie mają typu w nazwie, za to leżą w osobnych katalogach (H5-Render: docs/engine, rozdziały 6, 7 i 13).
    private static readonly Dictionary<string, ResourceKind> ByBinFolder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Geometries"] = ResourceKind.Geometry,
        ["AIGeometries"] = ResourceKind.Geometry,
        ["Skeletons"] = ResourceKind.Skeleton,
        ["Animations"] = ResourceKind.Animation,
        ["Effects"] = ResourceKind.Particles,
        ["Lights"] = ResourceKind.Light,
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

    private static ResourceKind FromXdbName(string path)
    {
        if (TypeInName().Match(path) is not { Success: true } match)
            return ResourceKind.Data;
        var type = match.Groups[1].Value;
        return ByType.TryGetValue(type, out var kind) ? kind
            : type.StartsWith("Window", StringComparison.OrdinalIgnoreCase) ? ResourceKind.Interface
            : ResourceKind.Data;
    }

    // Od prawej, bo typ w nazwie pliku jest ważniejszy niż typ folderu.
    [GeneratedRegex(@"(?:(?<=/|^)_|\.)\((\w+)\)(?=/|\.xdb$)", RegexOptions.IgnoreCase | RegexOptions.RightToLeft)]
    private static partial Regex TypeInName();
}
