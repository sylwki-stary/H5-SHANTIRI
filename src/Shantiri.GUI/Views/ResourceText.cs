using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Nazwy, liczby i ikony zasobów w postaci dla użytkownika.</summary>
internal static class ResourceText
{
    public static string Kind(ResourceKind kind) => kind switch
    {
        ResourceKind.Character => "Postać",
        ResourceKind.Model => "Model",
        ResourceKind.Geometry => "Geometria",
        ResourceKind.Texture => "Tekstura",
        ResourceKind.Material => "Materiał",
        ResourceKind.Skeleton => "Szkielet",
        ResourceKind.Animation => "Animacja",
        ResourceKind.Effect => "Efekt",
        ResourceKind.Particles => "Cząsteczki",
        ResourceKind.Light => "Światło",
        ResourceKind.Sound => "Dźwięk",
        ResourceKind.Interface => "Interfejs gry",
        ResourceKind.Text => "Tekst",
        ResourceKind.Script => "Skrypt",
        ResourceKind.Data => "Dane XDB",
        _ => "Inny plik",
    };

    /// <summary>Czy plik ma co pokazać w widoku Obiekt.</summary>
    public static bool IsViewable(ResourceFile file) => file.Extension is ".xdb" or ".dds" or ".txt" or ".lua"
        || file.Kind is ResourceKind.Geometry or ResourceKind.Skeleton or ResourceKind.Animation or ResourceKind.Sound;

    /// <summary>Klucz ikony z Themes/Icons.xaml.</summary>
    public static string Icon(ResourceKind kind) => kind switch
    {
        ResourceKind.Character => "IconObject",
        ResourceKind.Model or ResourceKind.Geometry => "IconModel",
        ResourceKind.Texture => "IconTexture",
        ResourceKind.Material => "IconMaterial",
        ResourceKind.Skeleton => "IconSkeleton",
        ResourceKind.Animation => "IconAnimation",
        ResourceKind.Effect or ResourceKind.Particles => "IconEffect",
        ResourceKind.Light => "IconLight",
        ResourceKind.Sound => "IconSound",
        ResourceKind.Text or ResourceKind.Script => "IconText",
        _ => "IconFile",
    };

    public static string SizeRange(ResourceSize size) => size switch
    {
        ResourceSize.Small => "do 10 KB",
        ResourceSize.Medium => "10–300 KB",
        _ => "ponad 300 KB",
    };

    public static string Extension(string extension) => extension.Length == 0 ? "bez rozszerzenia" : extension;

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:N1} KB",
        _ => $"{bytes / 1048576.0:N1} MB",
    };

    public static string Files(int count) => Count(count, "plik", "pliki", "plików");

    public static string Folders(int count) => Count(count, "folder", "foldery", "folderów");

    /// <summary>Biernik: "Używa go 1 plik", "Używają go 3 pliki".</summary>
    public static string Users(int count) =>
        $"{(count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? "Używają" : "Używa")} go {Files(count)}";

    public static string Count(int count, string one, string few, string many) => $"{count:N0} {Plural(count, one, few, many)}";

    private static string Plural(int count, string one, string few, string many) =>
        count == 1 ? one : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? few : many;
}
