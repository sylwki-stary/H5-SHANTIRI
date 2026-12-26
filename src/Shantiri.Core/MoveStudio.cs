namespace Shantiri.Core;

/// <param name="Mirror">Szkielet ma lewą i prawą stronę.</param>
/// <param name="Feet">Znaleziono nogi, które da się ugiąć tak, żeby stopa została na miejscu.</param>
/// <param name="Weapon">Znaleziono broń, przy której da się utrzymać dłonie.</param>
/// <param name="Parts">Da się oddzielić nogi, tułów i ręce, więc każda część może mieć inny ruch.</param>
public sealed record MoveAbilities(bool Mirror, bool Feet, bool Weapon, bool Parts);

/// <summary>Kość, którą da się ustawić w pozie.</summary>
/// <param name="Bone">Numer kości w szkielecie.</param>
/// <param name="CanMove">Można ją też przesunąć: ciało, broń, a dłoń i stopa pociągną za sobą całą kończynę. Pozostałe tylko się obracają, bo kości mają stałą długość.</param>
public sealed record PoseBone(int Bone, bool CanMove);

/// <summary>Liczy zmieniony ruch. Implementuje go moduł Animation. Można go wołać z dowolnego wątku.</summary>
public interface IMoveShaper
{
    MoveAbilities Check(ModelContent model);

    /// <summary>Kości, których ustawienie coś zmienia w wyglądzie modelu.</summary>
    IReadOnlyList<PoseBone> FindPoseBones(ModelContent model);

    /// <summary>Składa ruch z kilku. Wynik jest punktem wyjścia dla <see cref="Shape"/>.</summary>
    /// <param name="find">Podaje nazwę i animację z gry według klucza.</param>
    MixedMove Compose(ModelContent model, ModelAnimation animation, AnimationContent original, MoveMix mix, Func<string, (string Name, AnimationContent Content)> find);

    /// <summary>Przenosi ruch innej jednostki na szkielet tej.</summary>
    /// <param name="stance">Ruch, od którego pierwszej klatki jednostka stoi w swojej postawie.</param>
    /// <param name="donorStance">To samo u jednostki, od której jest ruch.</param>
    /// <exception cref="InvalidDataException">Budowa jednostek za bardzo się różni.</exception>
    AnimationContent Transfer(ModelContent model, AnimationContent stance, ModelContent donor, AnimationContent donorStance, string name, AnimationContent content);

    /// <summary>Jednostka stoi nieruchomo tak, jak w pierwszej klatce postawy.</summary>
    /// <param name="length">Ile to trwa, w sekundach.</param>
    /// <param name="hasHit">W połowie jest znacznik trafienia.</param>
    AnimationContent Stand(ModelContent model, AnimationContent stance, float length, bool hasHit);

    /// <param name="name">Nazwa animacji. Postawa i marsz powtarzają się, więc ich siła liczy się od średniej pozy.</param>
    /// <param name="original">Animacja z gry albo wynik <see cref="Compose"/>.</param>
    /// <returns>Ta sama animacja z nowym klipem. Przepis bez zmian oddaje animację bez zmian.</returns>
    AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit);
}

/// <summary>Jednostka otwarta do zmiany ruchów.</summary>
/// <param name="Animations">Ruchy z gry, bez zmian zapisanych w modach przez SHANTIRI.</param>
/// <param name="Added">Nazwy ruchów, które są tylko w modzie, na przykład dodane z pliku .glb.</param>
public sealed record MoveUnit(ResourceFile File, ModelContent Model, IReadOnlyList<ModelAnimation> Animations, IReadOnlyList<string> Added, MoveAbilities Abilities, IReadOnlyList<PoseBone> PoseBones)
{
    /// <summary>Jednostka ma zestaw animacji, do którego może trafić nowy ruch.</summary>
    public bool CanAdd { get; init; }
}

/// <param name="Sharers">Inne postacie, które używają zmienianych ruchów. Dostaną zmiany, chyba że jednostka ma mieć własne kopie.</param>
/// <param name="Replaced">Ruchy, które w modzie zmienił już import z pliku .glb. Zapis je zastąpi.</param>
/// <param name="Blocked">Ruchy, których nie da się teraz zapisać, razem z powodem.</param>
/// <param name="IsInGame">Gra ma już dokładnie te ruchy.</param>
/// <param name="IsSaved">W którymś modzie są ruchy zapisane w tej zakładce.</param>
public sealed record MoveCheck(IReadOnlyList<string> Sharers, IReadOnlyList<string> Replaced, IReadOnlyList<string> Blocked, bool IsInGame, bool IsSaved);

/// <summary>Ruch gotowy do pokazania.</summary>
/// <param name="Source">Złożony ruch przed zmianą tempa. Do jego chwil odnosi się <see cref="MoveTiming"/>. Bez składania to animacja z gry.</param>
/// <param name="Content">Animacja po wszystkich zmianach.</param>
public sealed record ShownMove(AnimationContent Source, AnimationContent Content)
{
    /// <summary>Cały klip, z którego wycięto kawałek. Null, gdy to klip z gry.</summary>
    public AnimationContent? Base { get; init; }
}

/// <summary>Otwiera i zapisuje ruchy jednostek. Implementuje to moduł Assets. Każda metoda czyta albo zapisuje pliki, więc wołaj ją poza wątkiem okna.</summary>
public interface IMoveStudio
{
    /// <param name="library">Spis z powiązaniami.</param>
    /// <exception cref="InvalidDataException">Obiekt nie ma modelu ze szkieletem albo animacji. Powód jest w treści.</exception>
    MoveUnit Open(IResourceLibrary library, ResourceFile file);

    /// <summary>Otwiera jednostkę, od której przyjdą ruchy. W przepisie wskazuje je <see cref="BorrowedMove"/> z tą ścieżką i kluczem animacji.</summary>
    /// <param name="path">Plik postaci. Liczą się jej ruchy z gry, bez zmian zapisanych w modach przez SHANTIRI.</param>
    /// <exception cref="InvalidDataException">Nie ma takiej jednostki albo jej budowa jest zbyt różna.</exception>
    MoveUnit OpenDonor(IResourceLibrary library, MoveUnit unit, string path);

    /// <summary>Animacja z gry po zmianach, dokładnie taka, jaka trafi do moda.</summary>
    /// <param name="animation">Ruch jednostki albo nowy, z <see cref="NewMove.Create"/>.</param>
    ShownMove Show(IResourceLibrary library, MoveUnit unit, ModelAnimation animation, MoveEdit edit);

    /// <summary>Co się stanie przy zapisie tych ruchów.</summary>
    MoveCheck Check(IResourceLibrary library, MoveUnit unit, UnitMoveEdits edits);

    /// <summary>Zapisuje w modzie wszystkie zmienione ruchy jednostki. Ruchy, które wróciły do oryginału, znikają z moda.</summary>
    /// <returns>Zapisane pliki.</returns>
    /// <exception cref="InvalidDataException">Nie da się złożyć działającego moda. Plik moda się wtedy nie zmienia.</exception>
    IReadOnlyList<string> Save(IResourceLibrary library, MoveUnit unit, UnitMoveEdits edits, string modPath);

    /// <summary>Usuwa ruchy tej jednostki ze wszystkich modów, więc gra wraca do oryginalnych.</summary>
    /// <returns>Zmienione mody.</returns>
    IReadOnlyList<string> Restore(IResourceLibrary library, MoveUnit unit);
}
