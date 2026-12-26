using System.Text.Json.Serialization;

namespace Shantiri.Core;

/// <summary>Skąd dodatek albo broń bierze ruch.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KitMotionKind>))]
public enum KitMotionKind
{
    /// <summary>Wagi kości z pliku części.</summary>
    File,

    /// <summary>Wagi najbliższych miejsc ciała, więc część zgina się razem z nim.</summary>
    Body,

    /// <summary>Jedna kość. Część jest sztywna.</summary>
    Bone,
}

/// <param name="Bone">Nazwa kości, gdy ruch daje jedna.</param>
public sealed record KitMotion(KitMotionKind Kind, string? Bone = null)
{
    public static KitMotion FromFile { get; } = new(KitMotionKind.File);
    public static KitMotion FromBody { get; } = new(KitMotionKind.Body);
}

/// <summary>Grupa dodatków na liście. Porządkuje wybór i niczego nie zmienia w modelu.</summary>
public sealed record KitGroup(string Id, string Name)
{
    public const string Head = "head", Shoulders = "shoulders", Arms = "arms", Torso = "torso", Back = "back", Belt = "belt", Legs = "legs", Other = "other";

    public static IReadOnlyList<KitGroup> All { get; } =
    [
        new(Head, "Na głowę"), new(Shoulders, "Na ramiona"), new(Torso, "Na tułów"), new(Back, "Na plecy"), new(Arms, "Na ręce"), new(Belt, "Do pasa"), new(Legs, "Na nogi"), new(Other, "Inne"),
    ];

    /// <summary>Grupa z tym znacznikiem. Dodatek bez grupy albo z nieznaną trafia do innych.</summary>
    public static KitGroup Find(string? id) => All.FirstOrDefault(group => group.Id == id) ?? All[^1];

    public override string ToString() => Name;
}
