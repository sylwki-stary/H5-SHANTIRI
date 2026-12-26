using System.Globalization;

namespace Shantiri.Core;

/// <summary>Skąd makieta bierze wygląd i ruchy jednostki.</summary>
/// <param name="Project">Ruchy z tego projektu, także bez zapisu do moda, albo null.</param>
/// <param name="Kit">Wygląd z tego zestawu, także bez zapisu do moda, albo null.</param>
public sealed record BattleSource(MoveProject? Project, ModelKit? Kit)
{
    public static BattleSource Game { get; } = new(null, null);
}

/// <summary>To, co o jednostce mówi opis stworzenia. Wartości początkowe są takie, jakie gra daje polom, których nie ma w pliku.</summary>
/// <param name="File">Opis stworzenia albo null, gdy żadne nie używa tej postaci.</param>
/// <param name="Jumps">Zamiast iść znika i pojawia się u celu.</param>
// H5-Render: docs/engine/ndb-meaning/creatures.md (CombatSize, Speed, Flying) i visuals.md (TeleportingMove)
public sealed record BattleFacts(ResourceFile? File, int Size = 1, int Speed = 3, bool Flies = false, bool Jumps = false);

/// <summary>Wygląd i ruchy gotowe na makietę.</summary>
/// <param name="Moves">Ruchy według nazwy.</param>
/// <param name="Problems">Ruchy, których nie da się odczytać.</param>
public sealed record BattleLook(ModelContent Model, IReadOnlyDictionary<string, AnimationContent> Moves, IReadOnlyList<string> Problems);

/// <summary>Czyta jednostki na makietę pola bitwy. Każda metoda czyta pliki, więc wołaj ją poza wątkiem okna.</summary>
public static class BattleUnits
{
    /// <summary>Szuka opisu stworzenia, które wygląda jak ta postać. Spis musi znać powiązania.</summary>
    public static BattleFacts ReadFacts(IResourceLibrary library, ResourceFile character)
    {
        var (look, creature) = (from visual in library.GetUsers(character)
                                where visual.ObjectType == "CreatureVisual"
                                from user in library.GetUsers(visual)
                                where user.ObjectType == "Creature"
                                select (visual, user)).FirstOrDefault();
        if (creature is null)
            return new((ResourceFile?)null);
        var source = library.ReadObject(creature);
        var none = new BattleFacts(creature);
        return new(creature, Math.Clamp(Read("CombatSize", none.Size), 1, 2), Math.Max(0, Read("Speed", none.Speed)), IsOn(source.Find("Flying")), IsOn(library.ReadObject(look).Find("TeleportingMove")?.Fields.FirstOrDefault(field => field.Name == "Use")));

        static bool IsOn(ResourceField? field) => field?.Text.Trim() is "true" or "1";

        int Read(string name, int missing) => int.TryParse(source.Find(name)?.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : missing;
    }

    /// <summary>Czyta jednostkę tak, jak zobaczy ją gra: z plików gry razem z modami.</summary>
    /// <exception cref="InvalidDataException">Postać nie ma modelu.</exception>
    public static BattleLook ReadGame(IResourceLibrary library, ResourceFile character)
    {
        var source = library.ReadObject(character);
        var model = library.ReadModel(character, source) ?? throw new InvalidDataException("Ta postać nie ma modelu.");
        return Read(model, library.FindAnimations(character, source).Where(animation => animation is { IsEffect: false, Effect: null }), animation => library.ReadAnimation(animation));
    }

    /// <summary>Czyta jednostkę z ruchami z projektu. Ruchy bez zmian są z gry.</summary>
    public static BattleLook ReadProject(IMoveStudio studio, IResourceLibrary library, ResourceFile character, MoveProject project)
    {
        var unit = studio.Open(library, character);
        return Read(unit.Model, unit.Animations.Concat(project.Edits.FindNew().Select(NewMove.Create)), animation => studio.Show(library, unit, animation, project.Edits.Find(animation.Key)).Content);
    }

    /// <summary>Czyta jednostkę z wyglądem i ruchami z zestawu.</summary>
    /// <param name="folder">Folder zestawu.</param>
    public static BattleLook ReadKit(IModelDesigner designer, IResourceLibrary library, ModelKit kit, string folder)
    {
        var workshop = designer.Open(library, kit, folder);
        return Read(workshop.Show(kit, kit.Look).Model, workshop.CanMove ? workshop.Animations : [], animation => workshop.ShowMove(kit, kit.Look, animation));
    }

    private static BattleLook Read(ModelContent model, IEnumerable<ModelAnimation> animations, Func<ModelAnimation, AnimationContent> read)
    {
        var (moves, problems) = (new Dictionary<string, AnimationContent>(StringComparer.Ordinal), new List<string>());
        foreach (var animation in animations)
        {
            // Zestaw areny jest pierwszy, więc jego ruchy wygrywają z ruchami z mapy o tej samej nazwie.
            string[] names = [.. animation.Name.Split(", ").Where(name => !moves.ContainsKey(name))];
            if (names.Length == 0)
                continue;
            try
            {
                var content = read(animation);
                foreach (var name in names)
                    moves.Add(name, content);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add($"Nie odczytano ruchu {animation.Name}. {e.Message}");
            }
        }
        return new(model, moves, problems);
    }
}
