namespace Shantiri.Core;

/// <summary>
/// Przepis na część wziętą z modelu innej jednostki. Zestaw pamięta tylko, skąd ją wziąć, a siatkę i teksturę program czyta za każdym razem z gry.
/// </summary>
/// <param name="Model">Ścieżka modelu w grze.</param>
/// <param name="Shape">Skrót kształtu jego siatki. Po nim widać, że numery trójkątów nadal pasują.</param>
/// <param name="Triangles">Wybrane trójkąty modelu, po jednym bicie na każdy.</param>
public sealed record KitOrigin(string Model, string Shape, byte[] Triangles)
{
    public static byte[] Pack(IReadOnlyList<bool> chosen)
    {
        var bits = new byte[(chosen.Count + 7) / 8];
        for (var triangle = 0; triangle < chosen.Count; triangle++)
            if (chosen[triangle])
                bits[triangle / 8] |= (byte)(1 << triangle % 8);
        return bits;
    }

    public bool IsSame(KitOrigin? other) => other is not null && (Model, Shape) == (other.Model, other.Shape) && Triangles.AsSpan().SequenceEqual(other.Triangles);

    public bool Has(int triangle) => triangle / 8 < Triangles.Length && (Triangles[triangle / 8] >> triangle % 8 & 1) != 0;
}

/// <summary>Model, którego szkielet pasuje do szkieletu jednostki.</summary>
/// <param name="Shared">Ile kości jednostki ma ten model, z tą samą nazwą, w tym samym miejscu szkieletu i z tą samą proporcją długości.</param>
/// <param name="Bones">Ile kości ma jednostka.</param>
public sealed record ModelRelative(ResourceFile Model, int Shared, int Bones)
{
    public float Share => (float)Shared / Math.Max(1, Bones);
}

/// <summary>Część modelu innej jednostki, którą można dodać do zestawu.</summary>
/// <param name="Part">Gotowa do dopisania do zestawu.</param>
/// <param name="EdgePoints">Ile punktów ma krawędź cięcia. Zero, gdy część żadnej nie ma.</param>
/// <param name="OpenPoints">W ilu z nich część nie styka się z resztą ciała.</param>
public sealed record RelativePart(KitPart Part, int EdgePoints, int OpenPoints);
