using System.Collections.Concurrent;
using Shantiri.Core;
using Xunit;
using static Shantiri.Assets.Tests.ContentTests;

namespace Shantiri.Assets.Tests;

/// <summary>Sprawdzenie całej gry na małej grze utworzonej w kodzie.</summary>
public sealed class GameCheckTests : IDisposable
{
    private const string Clip = "bin/Animations/00000000-0000-0000-0000-000000000002";

    private readonly GameFixture _game = new();

    public GameCheckTests()
    {
        ModelTests.AddTriangle(_game);
        AddText("model.xdb", "<Model><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("walk.xdb", "<BasicSkelAnim><uid>00000000-0000-0000-0000-000000000002</uid></BasicSkelAnim>");
        AddText("set.xdb", "<AnimSet><animations><Item><Kind>move</Kind><Anim href=\"/walk.xdb#xpointer(/BasicSkelAnim)\"/></Item></animations></AnimSet>");
        foreach (var name in new[] { "a", "b" })
            AddText($"{name}.xdb", "<Character><Model href=\"/model.xdb#xpointer(/Model)\"/><AnimSet href=\"/set.xdb#xpointer(/AnimSet)\"/></Character>");
        _game.AddLoose(Clip, new GrannyFile().Int(0x4C, 1).Link(0x50, 0x100).Link(0x100, 0x110)
            .Text(0x110, 0x180, "stand").Float(0x114, 1).Float(0x118, 0.04f).ToArray());
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void Good_files_are_drawn_and_each_animation_only_once()
    {
        var renderer = new FakeRenderer(isVisible: true);
        var progress = new ConcurrentQueue<GameCheckProgress>();

        var (result, library) = Run(renderer, new Progress(progress));

        // Mały trójkąt nie ma kości i to jest jedyna uwaga. Zgłasza ją jedna z postaci, bo animacja jest wspólna.
        var note = Assert.Single(result.Findings);
        Assert.Equal((GameCheckKind.Note, "Model nie ma szkieletu, więc animacja go nie porusza.", "move"), (note.Kind, note.Text, note.Where));
        Assert.Equal((4, 1, 4 * 3 + 1), (result.Models, result.Animations, result.Pictures)); // siatka, model i dwie postacie, każde z trzech stron
        Assert.Equal(result.Pictures, renderer.Count);
        Assert.Equal((library.Files.Count, library.Files.Count), (progress.Count, progress.Max(item => item.Done)));
        Assert.Contains(new("Character", 2, 2), result.Types);
        Assert.Contains("[1] Model nie ma szkieletu", GameCheckReport.CreateSummary(result, library, default), StringComparison.Ordinal);
    }

    [Fact]
    public void Findings_tell_faults_of_the_program_from_gaps_in_the_game()
    {
        AddText("broken.xdb", "<Model><Materials><Item href=\"/none.xdb#xpointer(/Material)\"/></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>");
        AddText("light.xdb", "<AmbientLight/>");
        _game.AddLoose("bad.dds", [1, 2, 3]);
        _game.AddLoose("strange.xyz", [1]);

        var (result, library) = Run(new FakeRenderer(isVisible: false));

        Assert.Equal(
        [
            (GameCheckKind.Failure, "Modelu nie widać w podglądzie."),
            (GameCheckKind.Unread, "To nie jest plik DDS."),
            (GameCheckKind.MissingInGame, "Gra nie ma wskazanego pliku: none.xdb"),
            (GameCheckKind.MissingInGame, "Brakuje materiału: none.xdb."),
            (GameCheckKind.Note, "Model nie ma szkieletu, więc animacja go nie porusza."),
        ], result.Findings.Select(finding => (finding.Kind, finding.Text)).Distinct());
        Assert.Contains(new(".xyz", 1, 0), result.Types);
        Assert.Contains(new("AmbientLight", 1, 1), result.Types);
        Assert.Contains($"Nieodczytane\tbad.dds [", GameCheckReport.CreateList(result), StringComparison.Ordinal);
        Assert.Contains("[1] Gra nie ma wskazanego pliku\n", GameCheckReport.CreateSummary(result, library, default).ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void Models_the_game_hides_on_purpose_are_not_faults()
    {
        AddText("glass.xdb", Model("<Texture href=\"/t.xdb#xpointer(/Texture)\"/><AlphaMode>AM_TRANSPARENT</AlphaMode>"));
        AddText("water.xdb", Model("<DielMirror>1</DielMirror><Effect>M_REFLECT_WATER</Effect>"));
        AddText("solid.xdb", Model("<Texture href=\"/t.xdb#xpointer(/Texture)\"/><AlphaMode>AM_OPAQUE</AlphaMode>"));
        AddText("arena.xdb", "<ArenaDesc/>");
        AddText("t.xdb", "<Texture><DestName href=\"t.dds\"/></Texture>");
        _game.AddLoose("t.dds", Dds(2, 2, 1, 32, 0xFF00, new byte[16]));

        var findings = Run(new FakeRenderer(isVisible: false)).Result.Findings;

        Assert.Equal((GameCheckKind.Note, "Model jest przezroczysty: jego tekstura nie ma w tych miejscach krycia."), Find("glass.xdb"));
        Assert.Equal((GameCheckKind.Note, "Ta woda pokazuje tylko odbicie, a w samym modelu nie ma co się odbić."), Find("water.xdb"));
        Assert.Equal((GameCheckKind.Failure, "Modelu nie widać w podglądzie."), Find("solid.xdb"));
        Assert.Equal((GameCheckKind.Note, "Ta scena nie ma w plikach gry żadnego modelu do pokazania."), Find("arena.xdb"));

        (GameCheckKind, string) Find(string name) => findings.Where(finding => finding.File.Name == name).Select(finding => (finding.Kind, finding.Text)).Single();
        static string Model(string material) =>
            $"<Model><Materials><Item href=\"#n:inline(Material)\" id=\"m\"><Material>{material}</Material></Item></Materials><Geometry href=\"/geometry.xdb#xpointer(/Geometry)\"/></Model>";
    }

    [Fact]
    public void Failure_of_one_file_does_not_stop_the_rest()
    {
        var (result, library) = Run(new FakeRenderer(isVisible: true, failsOn: "model.xdb"));

        Assert.Equal(library.Files.Count, result.Types.Sum(type => type.Count));
        var failures = result.Findings.Where(finding => finding.Kind == GameCheckKind.Failure).ToArray();
        Assert.Contains(failures, finding => finding.File.Name == "model.xdb" && finding.Text == "Nie narysowano. brak karty");
        Assert.DoesNotContain(failures, finding => finding.File.Name == "geometry.xdb");
    }

    [Fact]
    public void Every_part_of_a_hidden_model_may_have_its_own_reason()
    {
        ModelTests.AddTriangle(_game, 2);
        AddText("lake.xdb", """
            <Model><Materials>
            <Item href="#n:inline(Material)" id="a"><Material><DielMirror>1</DielMirror><Effect>M_REFLECT_WATER</Effect></Material></Item>
            <Item href="#n:inline(Material)" id="b"><Material><Texture href="/t.xdb#xpointer(/Texture)"/><AlphaMode>AM_ALPHA_TEST</AlphaMode></Material></Item>
            </Materials><Geometry href="/geometry.xdb#xpointer(/Geometry)"/></Model>
            """);
        AddText("t.xdb", "<Texture><DestName href=\"t.dds\"/></Texture>");
        _game.AddLoose("t.dds", Dds(2, 2, 1, 32, 0xFF00, new byte[16]));

        var finding = Assert.Single(Run(new FakeRenderer(isVisible: false)).Result.Findings, finding => finding.File.Name == "lake.xdb");

        Assert.Equal((GameCheckKind.Note, "Ta woda pokazuje tylko odbicie, a w samym modelu nie ma co się odbić. Model jest przezroczysty: jego tekstura nie ma w tych miejscach krycia."),
            (finding.Kind, finding.Text));
    }

    private (GameCheckResult Result, IResourceLibrary Library) Run(IModelRenderer renderer, IProgress<GameCheckProgress>? progress = null)
    {
        var library = _game.Load().WithLinks(TestContext.Current.CancellationToken);
        return (new GameCheck(library, renderer, new StillAnimator()).Run(progress, TestContext.Current.CancellationToken), library);
    }

    private void AddText(string path, string text) => _game.AddLoose(path, text, GameFixture.New);

    /// <summary>Widoczny model to jeden biały punkt na szarym tle.</summary>
    private sealed class FakeRenderer(bool isVisible, string? failsOn = null) : IModelRenderer
    {
        public int Count { get; private set; }

        public TextureImage Draw(ModelContent model, ModelView view)
        {
            Count++;
            if (model.Name == failsOn)
                throw new RenderException("brak karty");
            byte[] pixels = [.. Enumerable.Repeat((byte)128, view.Width * view.Height * 4)];
            if (isVisible)
                pixels.AsSpan(pixels.Length / 2, 4).Fill(255);
            return new(view.Width, view.Height, pixels);
        }

        public SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, System.Numerics.Vector2 point, float aspect) => null;

        public ModelHit? Find(ModelContent model, SceneCamera camera, ModelPose? pose, System.Numerics.Vector2 point, float aspect) => null;

        public void Dispose()
        {
        }
    }

    private sealed class StillAnimator : IAnimator
    {
        public ModelPose GetPose(ModelContent model, AnimationContent animation, float time, float passed = 0) => new([], []);

        public ModelPose GetPose(IReadOnlyList<BattleActor> actors, float seconds) => throw new NotSupportedException();

        public BoneTransform GetTransform(ClipContent clip, BoneTrack track, float time) => default;
    }

    private sealed class Progress(ConcurrentQueue<GameCheckProgress> values) : IProgress<GameCheckProgress>
    {
        public void Report(GameCheckProgress value) => values.Enqueue(value);
    }
}
