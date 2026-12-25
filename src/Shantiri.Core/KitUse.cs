namespace Shantiri.Core;

/// <summary>Do czego w projektancie modeli nadaje się model pliku zaznaczonego w zasobach.</summary>
/// <param name="HasBones">Model ma szkielet. Bez niego nowy zestaw dzieli się tylko na osobne siatki.</param>
/// <param name="Copy">Wersja z moda, od której może zacząć nowy zestaw, albo null, gdy gra pokazuje oryginał.</param>
/// <param name="Kits">Istniejące zestawy w tej samej kolejności, w jakiej je podano.</param>
public sealed record KitUse(ResourceFile Model, bool HasBones, ModelCopy? Copy, IReadOnlyList<KitFit> Kits)
{
    /// <summary>Czy obiekty tego typu XDB pokazują jakiś model. Czy ten konkretny go ma, widać dopiero w jego plikach.</summary>
    public static bool HasModel(string? type) => type is "Character" or "Model" or "Creature" or "CreatureVisual"
        || type is not null && type.StartsWith("AdvMap", StringComparison.Ordinal) && type.EndsWith("Shared", StringComparison.Ordinal);
}

/// <summary>Czy model nadaje się do tego zestawu.</summary>
/// <param name="IsSame">Zestaw jest właśnie z tego modelu.</param>
/// <param name="Relative">Zgodność szkieletów albo null, gdy nie pasują. Wtedy model można tylko dodać w całości.</param>
public sealed record KitFit(ModelKit Kit, bool IsSame, ModelRelative? Relative);
