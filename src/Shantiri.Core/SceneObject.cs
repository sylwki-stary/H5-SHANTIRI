using System.Numerics;

namespace Shantiri.Core;

/// <summary>Obiekt z listy mapy albo sceny. Mają go wszystkie modele, które do niego należą, więc podgląd wie, co wskazał użytkownik.</summary>
/// <param name="number">Numer na liście obiektów pliku, od jednego.</param>
/// <param name="entry">Element tej listy.</param>
// Zwykła klasa, bo dwa jednakowo zapisane obiekty to nadal dwa obiekty.
public sealed class SceneObject(int number, ResourceField entry)
{
    public int Number => number;
    public ResourceField Entry => entry;
}

/// <summary>Miejsce obiektu, którego nie widać jako osobnego modelu: niewidzialnego, takiego, który jest samym efektem, albo kawałka gruntu.</summary>
/// <param name="Ground">Części, które leżą na gruncie, już we współrzędnych sceny. Puste, gdy obiekt jest punktem.</param>
public sealed record SceneMark(SceneObject Source, Vector3 Place, IReadOnlyList<ModelPart> Ground);

/// <summary>To, co program mówi o wskazanym obiekcie.</summary>
/// <param name="Name">Nazwa z gry, a bez niej nazwa pliku.</param>
/// <param name="Facts">Rodzaj obiektu, a na mapie także pole i właściciel.</param>
/// <param name="File">Plik z opisem obiektu albo null, gdy gra go nie ma.</param>
public sealed record SceneObjectFacts(string Name, string Facts, ResourceFile? File);
