namespace Shantiri.Core;

/// <param name="Mirror">Szkielet ma lewą i prawą stronę.</param>
/// <param name="Feet">Znaleziono nogi, które da się ugiąć tak, żeby stopa została na miejscu.</param>
/// <param name="Weapon">Znaleziono broń, przy której da się utrzymać dłonie.</param>
public sealed record MoveAbilities(bool Mirror, bool Feet, bool Weapon);

/// <summary>Liczy zmieniony ruch. Implementuje go moduł Animation. Można go wołać z dowolnego wątku.</summary>
public interface IMoveShaper
{
    MoveAbilities Check(ModelContent model);

    /// <param name="name">Nazwa animacji. Postawa i marsz powtarzają się, więc ich siła liczy się od średniej pozy.</param>
    /// <returns>Ta sama animacja z nowym klipem. Przepis bez zmian oddaje animację z gry.</returns>
    AnimationContent Shape(ModelContent model, string name, AnimationContent original, MoveEdit edit);
}

/// <summary>Jednostka otwarta do zmiany ruchów.</summary>
/// <param name="Animations">Ruchy z gry, bez zmian zapisanych w modach przez SHANTIRI.</param>
/// <param name="Added">Nazwy ruchów, które są tylko w modzie, na przykład dodane z pliku .glb.</param>
public sealed record MoveUnit(ResourceFile File, ModelContent Model, IReadOnlyList<ModelAnimation> Animations, IReadOnlyList<string> Added, MoveAbilities Abilities);

/// <param name="Sharers">Inne postacie, które używają zmienianych ruchów. Dostaną zmiany, chyba że jednostka ma mieć własne kopie.</param>
/// <param name="Replaced">Ruchy, które w modzie zmienił już import z pliku .glb. Zapis je zastąpi.</param>
/// <param name="Blocked">Ruchy, których nie da się teraz zapisać, razem z powodem.</param>
/// <param name="IsInGame">Gra ma już dokładnie te ruchy.</param>
/// <param name="IsSaved">W którymś modzie są ruchy zapisane w tej zakładce.</param>
public sealed record MoveCheck(IReadOnlyList<string> Sharers, IReadOnlyList<string> Replaced, IReadOnlyList<string> Blocked, bool IsInGame, bool IsSaved);

/// <summary>Otwiera i zapisuje ruchy jednostek. Implementuje to moduł Assets. Każda metoda czyta albo zapisuje pliki, więc wołaj ją poza wątkiem okna.</summary>
public interface IMoveStudio
{
    /// <param name="library">Spis z powiązaniami.</param>
    /// <exception cref="InvalidDataException">Obiekt nie ma modelu ze szkieletem albo animacji. Powód jest w treści.</exception>
    MoveUnit Open(IResourceLibrary library, ResourceFile file);

    /// <summary>Animacja z gry po zmianach, dokładnie taka, jaka trafi do moda.</summary>
    AnimationContent Show(IResourceLibrary library, MoveUnit unit, ModelAnimation animation, MoveEdit edit);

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
