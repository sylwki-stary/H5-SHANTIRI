using System.Reflection;

namespace Shantiri.Engine;

public static class ProductInfo
{
    public const string Name = "SHANTIRI";

    /// <summary>Wersja z Directory.Build.props, bez dopisanego identyfikatora commita.</summary>
    public static string Version { get; } =
        typeof(ProductInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
}
