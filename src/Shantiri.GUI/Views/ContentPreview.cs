using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shantiri.Core;

namespace Shantiri.GUI.Views;

/// <summary>Obraz i opis zawartości pliku: tekstury, siatki, szkieletu, animacji albo modelu, który z nich korzysta.</summary>
/// <param name="Facts">Najważniejsze liczby, po jednej w wierszu.</param>
/// <param name="Rows">Szczegóły do listy pól.</param>
/// <param name="Problem">Dlaczego czegoś nie udało się odczytać.</param>
internal sealed record ContentPreview(TextureImage? Texture, string Facts, IReadOnlyList<FieldRow> Rows, string? Problem)
{
    // Postać wskazuje model, a on pliki z siatką i szkieletem.
    private const int MaxDepth = 3;

    private const int MaxExcerpt = 600;

    public bool HasTexture => Texture is not null;

    /// <summary>Treść pliku tekstowego albo skryptu, a w pozostałych null.</summary>
    public string? Text { get; init; }

    /// <summary>Dźwięk do odsłuchania, a w pozostałych null.</summary>
    public GameSound? Sound { get; init; }

    /// <summary>Początek treści, tyle, ile mieści się w inspektorze.</summary>
    public string? Excerpt => Text is { Length: > MaxExcerpt } ? $"{Text[..MaxExcerpt]}…" : Text;

    /// <summary>Czyta pliki, więc wołaj poza wątkiem okna. Zwraca null, gdy nie ma czego pokazać.</summary>
    /// <param name="root">Obiekt z pliku XDB, a dla innego pliku null.</param>
    public static ContentPreview? Read(IResourceLibrary library, ResourceFile file, ResourceObject? root, int textureSize = int.MaxValue)
    {
        var (facts, rows, problems) = (new List<string>(), new List<FieldRow>(), new List<string>());
        TextureImage? texture = null;
        string? text = null;
        try
        {
            if (library.ReadSound(file, root) is { } sound)
                return new(null, Describe(sound.Content),
                    [new("Zawartość: dźwięk", sound.Path, 0, false), .. CreateRows(sound.Content)], null) { Sound = sound };
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            return new(null, "", [], e.Message);
        }
        foreach (var part in root is null ? [file] : FindFiles(library, root, MaxDepth, problems).Distinct())
        {
            try
            {
                if (library.ReadContent(part, textureSize) is not { } content)
                    continue;
                texture ??= (content as TextureContent)?.Image;
                text ??= (content as TextContent)?.Text;
                facts.Add(Describe(content));
                rows.Add(new($"Zawartość: {ResourceText.Kind(part.Kind).ToLowerInvariant()}", part.Path, 0, false));
                rows.AddRange(CreateRows(content));
                if (content is TextContent { Problem: { } unread })
                    problems.Add(unread);
            }
            catch (Exception e) when (IsReadProblem(e))
            {
                problems.Add($"{part.Name}: {e.Message}");
            }
        }
        return facts.Count + problems.Count == 0 ? null
            : new(texture, string.Join('\n', facts), rows, problems.Count == 0 ? null : string.Join('\n', problems)) { Text = text };
    }

    /// <param name="hasAlpha">Bez przezroczystości widać cały obraz. W teksturach modeli kanał alfa często znaczy coś innego.</param>
    /// <param name="maxSize">Większy obraz jest zmniejszany.</param>
    public static BitmapSource CreateImage(TextureImage image, bool hasAlpha, int maxSize = int.MaxValue)
    {
        BitmapSource bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96,
            hasAlpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, image.Pixels, image.Width * 4);
        var scale = (double)maxSize / Math.Max(image.Width, image.Height);
        if (scale < 1)
            bitmap = new CachedBitmap(new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        return bitmap;
    }

    private static string Channels(int count) => count switch { 1 => "mono", 2 => "stereo", _ => ResourceText.Count(count, "kanał", "kanały", "kanałów") };

    private static bool IsReadProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException;

    private static List<ResourceFile> FindFiles(IResourceLibrary library, ResourceObject root, int depth, List<string> problems)
    {
        List<ResourceFile> files = [];
        try
        {
            if ((library.FindTexture(root) ?? root.ContentFile) is { } own)
                files.Add(own);
            foreach (var field in root.Fields.Where(field => depth > 0 && field.Name is "Model" or "Geometry" or "Skeleton"))
            {
                if (library.ReadObject(field) is { } part)
                    files.AddRange(FindFiles(library, part, depth - 1, problems));
            }
        }
        catch (Exception e) when (IsReadProblem(e))
        {
            problems.Add(e.Message);
        }
        return files;
    }

    private static string Describe(ResourceContent content) => content switch
    {
        TextureContent texture => $"{texture.Width} × {texture.Height}, {texture.Format}, {ResourceText.Count(texture.Levels, "poziom", "poziomy", "poziomów")}",
        GeometryContent geometry => string.Join(", ",
                ResourceText.Count(geometry.Meshes.Count, "siatka", "siatki", "siatek"),
                Vertices(geometry.Meshes.Sum(mesh => mesh.Parts.Sum(part => part.Vertices.Length))),
                Triangles(geometry.Meshes.Sum(mesh => mesh.Parts.Sum(part => part.Indices.Length / 3))))
            + $"\nWymiary: {geometry.Max.X - geometry.Min.X:N2} × {geometry.Max.Y - geometry.Min.Y:N2} × {geometry.Max.Z - geometry.Min.Z:N2}",
        TextContent text => $"{ResourceText.Count(text.Text.AsSpan().TrimEnd('\n').Count('\n') + 1, "wiersz", "wiersze", "wierszy")}, "
            + $"{ResourceText.Count(text.Text.Length, "znak", "znaki", "znaków")}, {text.Encoding}",
        SoundContent sound => $"{SoundPreview.FormatTime(sound.Duration)}, {sound.Rate:N0} Hz, {Channels(sound.Channels)}, {sound.Format}",
        SkeletonContent skeleton => ResourceText.Count(skeleton.Bones.Count, "kość", "kości", "kości"),
        ClipContent clip => $"{clip.Duration:N2} s, {ResourceText.Count(clip.Tracks.Count, "ścieżka kości", "ścieżki kości", "ścieżek kości")}, "
            + ResourceText.Count(clip.Markers.Count, "znacznik", "znaczniki", "znaczników"),
        _ => "",
    };

    private static IEnumerable<FieldRow> CreateRows(ResourceContent content) => content switch
    {
        TextureContent texture =>
        [
            new("Wymiary", $"{texture.Width} × {texture.Height}", 1, false),
            new("Format", texture.Format, 1, false),
            new("Poziomy", $"{texture.Levels}", 1, false),
        ],
        // Każda część siatki ma własny materiał.
        GeometryContent geometry => geometry.Meshes.SelectMany((mesh, m) => mesh.Parts
            .Select((part, p) => new FieldRow($"Część {p + 1}",
                $"{Vertices(part.Vertices.Length)}, {Triangles(part.Indices.Length / 3)}{(part.Skin.Length > 0 ? ", porusza się z kośćmi" : "")}", 2, false))
            .Prepend(new($"Siatka {m + 1}", "", 1, false))),
        SoundContent sound =>
        [
            new("Czas", $"{sound.Duration:N3} s", 1, false),
            new("Próbki", $"{sound.Length:N0}, {sound.Rate:N0} na sekundę", 1, false),
            new("Kanały", Channels(sound.Channels), 1, false),
            new("Format", sound.Format, 1, false),
        ],
        SkeletonContent skeleton => skeleton.Bones.Select(bone =>
            new FieldRow(bone.Name, bone.Parent < 0 ? "kość główna" : $"pod kością {skeleton.Bones[bone.Parent].Name}", 1, false)),
        ClipContent clip =>
        [
            new("Nazwa", clip.Name, 1, false),
            new("Czas", $"{clip.Duration:N3} s", 1, false),
            new("Odstęp klatek", $"{clip.TimeStep:N3} s", 1, false),
            new("Ścieżki kości", $"{clip.Tracks.Count}", 1, false),
            .. clip.Markers.Select(marker => new FieldRow($"Znacznik {marker.Time:N3} s", marker.Text, 1, false)),
        ],
        _ => [],
    };

    private static string Vertices(int count) => ResourceText.Count(count, "wierzchołek", "wierzchołki", "wierzchołków");

    private static string Triangles(int count) => ResourceText.Count(count, "trójkąt", "trójkąty", "trójkątów");
}
