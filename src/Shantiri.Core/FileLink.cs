namespace Shantiri.Core;

/// <summary>Pole, przez które obiekt wskazuje kolejny plik.</summary>
/// <param name="Type">Typ obiektu, który ma to pole.</param>
/// <param name="Name">Nazwa pola. W tablicy nazwa pola jej elementu.</param>
/// <param name="Target">Typ obiektu, który tu pasuje.</param>
/// <param name="List">Tablica, w której jest pole, albo pusty tekst.</param>
public sealed record LinkField(string Type, string Name, string Title, string Target, string List = "")
{
    /// <summary>Pola wszystkich typów, do których prowadzą klocki obiektu mapy. Dzięki nim widać też miejsca, które w pliku są puste.</summary>
    // H5-Render: docs/engine/05-ndb-classes.md i research/evidence/RN140A-fields.csv. Badania podają pola, ale nie typ celu, więc pochodzi on
    // z odwołań w plikach gry.
    public static IReadOnlyList<LinkField> All { get; } =
    [
        new("Model", "Item", "Materiał", "Material", "Materials"),
        new("Model", "Geometry", "Siatka", "Geometry"),
        new("Model", "Skeleton", "Szkielet", "Skeleton"),
        new("Model", "Item", "Animacja", "BasicSkelAnim", "Animations"),
        new("Material", "Texture", "Tekstura", "Texture"),
        new("Material", "Bump", "Bump", "Texture"),
        new("Material", "Gloss", "Połysk", "Texture"),
        new("Material", "Mirror", "Lustro", "Texture"),
        new("Material", "DetailTexture", "Szczegóły", "Texture"),
        new("CubeTexture", "PositiveX", "Ściana +X", "Texture"),
        new("CubeTexture", "NegativeX", "Ściana -X", "Texture"),
        new("CubeTexture", "PositiveY", "Ściana +Y", "Texture"),
        new("CubeTexture", "NegativeY", "Ściana -Y", "Texture"),
        new("CubeTexture", "PositiveZ", "Ściana +Z", "Texture"),
        new("CubeTexture", "NegativeZ", "Ściana -Z", "Texture"),
        new("Geometry", "AIGeometry", "Bryła do zderzeń", "AIGeometry"),
        new("Skeleton", "Item", "Animacja", "BasicSkelAnim", "Animations"),
        new("AnimSet", "Anim", "Ruch", "BasicSkelAnim", "animations"),
        new("BasicSkelAnim", "Sound", "Dźwięk", "Sound"),
        new("BasicSkelAnim", "Effect", "Efekt", "Effect"),
        new("BasicSkelAnim", "SpeedLineMaterial", "Smuga broni", "Material"),
        new("Effect", "Item", "Cząsteczki", "ParticleInstance", "Instances"),
        new("Effect", "Item", "Światło", "LightInstance", "Lights"),
        new("Effect", "Item", "Model", "ModelInstance", "Models"),
        new("ParticleInstance", "Particle", "Nagranie cząsteczek", "Particle"),
        new("ParticleInstance", "Item", "Tekstura", "Texture", "Textures"),
        new("LightInstance", "Light", "Nagranie światła", "AnimLight"),
        new("ModelInstance", "Model", "Model", "Model"),
        new("ModelInstance", "SkelAnim", "Ruch", "BasicSkelAnim"),
        new("Sound", "FinalSound", "Dźwięk na koniec", "Sound"),
        new("SoundEffect", "Item", "Dźwięk", "SoundInstance", "instances"),
        new("SoundInstance", "Sound", "Dźwięk", "Sound"),
    ];

    public static LinkField? Find(string type, string list, string name) => All.FirstOrDefault(field => field.Type == type && field.List == list && field.Name == name);
}

/// <summary>Jeden odnośnik w pliku XDB albo puste miejsce na niego.</summary>
/// <param name="Place">Miejsce w pliku. Rozumie je tylko <see cref="IResourceLibrary.ReplaceLink"/>, i to dla tej samej zawartości pliku.</param>
/// <param name="Field">Nazwa pola w pliku.</param>
/// <param name="Title">Nazwa dla użytkownika.</param>
/// <param name="Type">Typ obiektu, który tu pasuje, albo null, gdy to plik z samymi danymi.</param>
public sealed record FileLink(string Place, string Field, string Title, string? Type)
{
    /// <summary>Wskazany plik. Pusty tekst, gdy pole jest puste albo ma obiekt w środku.</summary>
    public string Path { get; init; } = "";

    /// <summary>Null, gdy pliku nie ma.</summary>
    public ResourceFile? File { get; init; }

    /// <summary>Obiekt jest zapisany w środku tego samego pliku, a jego odnośniki są w <see cref="Links"/>.</summary>
    public bool IsInline { get; init; }

    public IReadOnlyList<FileLink> Links { get; init; } = [];
}

/// <summary>Plik z dysku przygotowany dla gry.</summary>
/// <param name="Path">Ścieżka, na którą ma wskazać odnośnik.</param>
/// <param name="Files">Ten plik i wszystko, co trzeba do niego dołożyć.</param>
/// <param name="Notes">Co się zmieniło po drodze i czego zabrakło.</param>
public sealed record ImportedFile(string Path, IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<string> Notes);
