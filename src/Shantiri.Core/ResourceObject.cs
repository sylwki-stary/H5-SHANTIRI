namespace Shantiri.Core;

/// <summary>Obiekt bazy gry: cały plik XDB albo obiekt zapisany w środku innego.</summary>
/// <param name="Type">Typ z pliku, na przykład Character albo Model.</param>
/// <param name="Id">Identyfikator obiektu zapisanego w środku innego, w pozostałych null.</param>
/// <param name="Fields">Tylko pola zapisane w pliku. Pozostałym gra daje wartości domyślne.</param>
public sealed record ResourceObject(string Type, ResourceKind Kind, string? Id, IReadOnlyList<ResourceField> Fields)
{
    /// <summary>Plik z danymi tego obiektu, na przykład DDS tekstury albo BIN siatki. Null, gdy obiekt go nie ma albo brakuje go w grze.</summary>
    public ResourceFile? ContentFile => Fields.FirstOrDefault(item => item.Name is "DestName" or "uid")?.Link?.File;

    /// <summary>Pole o tej nazwie albo null, gdy w pliku go nie ma.</summary>
    public ResourceField? Find(string name) => Fields.FirstOrDefault(field => field.Name == name);
}

/// <param name="Name">Nazwa pola. Elementy tablic nazywają się Item.</param>
/// <param name="Text">Wartość, a przy odwołaniu ścieżka. Puste, gdy pole ma podpola albo obiekt.</param>
/// <param name="Fields">Pola struktury albo elementy tablicy.</param>
public sealed record ResourceField(string Name, string Text, IReadOnlyList<ResourceField> Fields)
{
    /// <summary>Odwołanie do innego pliku albo do obiektu o podanym identyfikatorze.</summary>
    public ResourceLink? Link { get; init; }

    /// <summary>Obiekt zapisany w tym polu.</summary>
    public ResourceObject? Object { get; init; }
}

/// <param name="Path">Ścieżka w grze, po uwzględnieniu folderu pliku z odwołaniem.</param>
/// <param name="File">Wskazany plik albo null, gdy gra go nie ma.</param>
/// <param name="ObjectId">Identyfikator obiektu w środku pliku albo null, gdy chodzi o cały plik.</param>
public sealed record ResourceLink(string Path, ResourceFile? File, string? ObjectId, bool IsMissing)
{
    /// <summary>Zapis w pliku od znaku #, na przykład #xpointer(/Texture). Pusty, gdy go nie ma.</summary>
    public string Fragment { get; init; } = "";
}
