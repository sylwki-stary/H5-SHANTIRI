using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>
/// Materiał części: połysk, odbicia, świecenie i przezroczystość. Null zostawia to, co ma materiał z gry albo z pliku części.
/// </summary>
/// <param name="Gloss">Siła połysku, od 0 do 1.</param>
/// <param name="Sharpness">Od szerokiego, miękkiego odblasku (0) do małego i ostrego (1).</param>
/// <param name="Mirror">Siła odbicia otoczenia, od 0 do 1, jak na metalu.</param>
/// <param name="IsGlowing">Światło i cień nie zmieniają koloru, więc część wygląda, jakby świeciła.</param>
/// <param name="Opacity">Krycie, od 0 do 1.</param>
public sealed record KitFinish(float? Gloss = null, float? Sharpness = null, float? Mirror = null, bool? IsGlowing = null, float? Opacity = null)
{
    public static KitFinish Original { get; } = new();

    [JsonIgnore]
    public bool IsOriginal => this == Original;

    /// <summary>Same różnice względem drugiego materiału.</summary>
    public KitFinish Without(KitFinish other) => new(Gloss == other.Gloss ? null : Gloss, Sharpness == other.Sharpness ? null : Sharpness, Mirror == other.Mirror ? null : Mirror,
        IsGlowing == other.IsGlowing ? null : IsGlowing, Opacity == other.Opacity ? null : Opacity);

    /// <summary>Uzupełnia puste pola wartościami z drugiego materiału.</summary>
    public KitFinish Over(KitFinish other) => new(Gloss ?? other.Gloss, Sharpness ?? other.Sharpness, Mirror ?? other.Mirror, IsGlowing ?? other.IsGlowing, Opacity ?? other.Opacity);
}

/// <summary>Własna tekstura w miejsce tej, którą ma materiał części. Zmienione kolory nakładają się na nią.</summary>
/// <param name="Material">Nazwa materiału części.</param>
/// <param name="File">Nazwa pliku PNG w folderze zestawu.</param>
public sealed record KitTexture(string Material, string File)
{
    private const string Mark = ".tekstura-", Extension = ".png";

    /// <summary>Nazwa pliku, która dla tej samej treści jest zawsze taka sama.</summary>
    public static string CreateName(string material, byte[] content) =>
        $"{ModelKitStore.Clean(material, "Material")}{Mark}{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))[..8].ToLowerInvariant()}{Extension}";

    /// <summary>Czy ten plik zapisał program jako teksturę części.</summary>
    public static bool IsNameOf(string file) => file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && file.LastIndexOf(Mark, StringComparison.Ordinal) is > 0 and var at
        && file[(at + Mark.Length)..^Extension.Length] is { Length: 8 } hash && hash.All(char.IsAsciiHexDigit);
}

/// <summary>Tekstura, którą można zapisać do pliku i zastąpić własną.</summary>
/// <param name="Material">Nazwa materiału części.</param>
/// <param name="IsOwn">Zastępuje już tę z gry albo z pliku części.</param>
public sealed record PartTexture(string Material, int Width, int Height, bool IsOwn);

/// <summary>Kawałki części wskazane na modelu.</summary>
/// <param name="Triangles">Numery trójkątów w tej części.</param>
/// <param name="Total">Ile trójkątów ma teraz cała część.</param>
/// <param name="IsJoined">Kawałek jest zrośnięty z resztą części, więc po usunięciu zostanie w niej dziura.</param>
public sealed record PartPiece(IReadOnlySet<int> Triangles, int Total, bool IsJoined);

/// <summary>Co zaznacza kliknięcie części.</summary>
public enum PieceReach
{
    /// <summary>Osobny kawałek siatki, na przykład sakiewka. Gdy jest nim prawie cała część, to jej płat z osobnym miejscem na teksturze.</summary>
    Piece,

    /// <summary>Wszystko z tego samego materiału, na przykład cała kolczuga.</summary>
    Material,

    /// <summary>Trójkąty wokół wskazanego.</summary>
    Brush,
}

/// <summary>Kawałki, które podgląd wyróżnia kolorem.</summary>
/// <param name="Part">Znacznik własnej części albo null, gdy to część z gry.</param>
public sealed record KitMark(string? Slot, string? Part, IReadOnlySet<int> Triangles, System.Numerics.Vector3 Color);
