using Shantiri.Assets.Kits;
using Shantiri.Assets.Moves;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ExchangeFixture;

namespace Shantiri.Assets.Tests;

/// <summary>Jednostki na makietę pola bitwy: z gry, z projektu ruchów i z zestawu, zanim cokolwiek trafi do moda.</summary>
public sealed class BattleUnitsTests : IDisposable
{
    private readonly ExchangeFixture _game = new();

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Size_speed_and_flight_come_from_the_creature()
    {
        _game.AddText("Units/Hero.(Look).xdb", "<CreatureVisual><AnimCharacter href=\"Hero.(Character).xdb#xpointer(/Character)\"/><TeleportingMove><Use>true</Use></TeleportingMove></CreatureVisual>");
        _game.AddText("Units/Hero.(Creature).xdb", "<Creature><Speed>7</Speed><CombatSize>2</CombatSize><Flying>true</Flying><Visual href=\"Hero.(Look).xdb#xpointer(/CreatureVisual)\"/></Creature>");
        _game.AddText("Units/Twin.(Look).xdb", "<CreatureVisual><AnimCharacter href=\"Twin.(Character).xdb#xpointer(/Character)\"/></CreatureVisual>");
        var library = _game.Load();

        var facts = BattleUnits.ReadFacts(library, library.GetFile(Hero)!);

        Assert.Equal((2, 7, true, true), (facts.Size, facts.Speed, facts.Flies, facts.Jumps));
        Assert.Equal("Hero", facts.File!.ShortName);
        Assert.Null(BattleUnits.ReadFacts(library, library.GetFile(Twin)!).File); // jest wygląd, ale nie ma stwora
        _game.AddText("Units/Twin.(Creature).xdb", "<Creature><Visual href=\"Twin.(Look).xdb#xpointer(/CreatureVisual)\"/></Creature>");
        library = _game.Load();
        facts = BattleUnits.ReadFacts(library, library.GetFile(Twin)!);
        Assert.Equal((1, 3, false, false), (facts.Size, facts.Speed, facts.Flies, facts.Jumps)); // wartości gry dla pustych pól
    }

    [Fact]
    public void Unsaved_project_changes_only_its_own_moves()
    {
        _game.AddText(Set, "<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"Anims/move.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>hit</Kind><Anim href=\"Anims/hit.xdb#xpointer(/BasicSkelAnim)\"/></Item><Item><Kind>cast</Kind><Anim href=\"Anims/lost.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        foreach (var name in new[] { "move", "hit" })
            _game.AddText($"Units/Anims/{name}.xdb", $"<BasicSkelAnim><uid>{Clip[^36..]}</uid></BasicSkelAnim>");
        var library = _game.Load();
        var file = library.GetFile(Hero)!;
        var studio = new MoveStudio(new MoveStudioTests.FastShaper());
        var key = studio.Open(library, file).Animations.First(animation => animation.Name.Contains("move")).Key;
        var project = new MoveProject("1", "Szybciej", new UnitMoveEdits(Hero, new Dictionary<string, MoveEdit>()).Set(key, new() { Tempo = 2 }));

        var game = BattleUnits.ReadGame(library, file);
        var changed = BattleUnits.ReadProject(studio, library, file, project);

        Assert.Equal((1, 1), (game.Moves["move"].Clip.Duration, game.Moves["hit"].Clip.Duration));
        Assert.Equal((0.5f, 1), (changed.Moves["move"].Clip.Duration, changed.Moves["hit"].Clip.Duration));
        Assert.DoesNotContain("cast", game.Moves.Keys); // odwołanie do pliku, którego nie ma
    }

    [Fact]
    public void Kit_gives_its_own_look()
    {
        var library = _game.Load();
        var designer = new ModelDesigner(new LinearAnimator());

        var look = BattleUnits.ReadKit(designer, library, designer.CreateKit(library, library.GetFile(Model)!, "Bohater"), "");

        Assert.NotEmpty(look.Model.Parts);
        Assert.NotEmpty(look.Moves);
    }
}
