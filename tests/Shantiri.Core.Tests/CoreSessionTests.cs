using Xunit;

namespace Shantiri.Core.Tests;

public sealed class CoreSessionTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Keeps_modules_in_the_given_order()
    {
        var session = CreateSession(new FakeModule("B"), new FakeModule("A"));

        Assert.Equal(["B", "A"], session.Modules.Select(m => m.Name));
    }

    [Fact]
    public void Rejects_the_same_module_twice()
    {
        Assert.Throws<ArgumentException>(() => CreateSession(new FakeModule("Files"), new FakeModule("files")));
    }

    [Fact]
    public void Version_has_no_commit_suffix()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", ProductInfo.Version);
    }

    [Fact]
    public void Missing_game_folder_is_reported_until_a_good_one_is_chosen()
    {
        var session = CreateSession();
        Assert.Equal(MessageSeverity.Error, Assert.Single(session.Messages.Items).Severity);

        session.SetGameFolder(_folder.Create("empty"));
        Assert.False(session.GameFolder!.IsReady);
        Assert.Contains("data", Assert.Single(session.Messages.Items).Text);

        session.SetGameFolder(_folder.CreateGame());
        Assert.True(session.GameFolder.IsReady);
        Assert.Empty(session.Messages.Items);
    }

    [Fact]
    public void Game_folder_is_remembered_and_can_be_detached()
    {
        var game = _folder.CreateGame();
        CreateSession().SetGameFolder(game);

        var next = CreateSession();
        Assert.Equal(game, next.GameFolder?.Path);

        next.SetGameFolder(null);
        Assert.Null(CreateSession().GameFolder);
    }

    [Fact]
    public void Refresh_notices_a_change_in_the_game_folder()
    {
        var game = _folder.CreateGame();
        var session = CreateSession();
        session.SetGameFolder(game);

        File.Delete(Path.Combine(game, "data", "data.pak"));
        session.RefreshGameFolder();

        Assert.False(session.GameFolder!.IsReady);
        Assert.Single(session.Messages.Items);
    }

    [Fact]
    public void Unreadable_settings_give_a_warning_instead_of_a_crash()
    {
        File.WriteAllText(Path.Combine(_folder.Create("Data"), "settings.json"), "{ uszkodzone");

        var session = CreateSession();

        Assert.Contains(session.Messages.Items, message => message.Severity == MessageSeverity.Warning);
    }

    [Fact]
    public void Failed_save_is_reported_and_the_choice_still_works()
    {
        // Plik w miejscu katalogu danych uniemożliwia zapis.
        File.WriteAllText(Path.Combine(_folder.Path, "Data"), "");
        var session = CreateSession();

        session.SetGameFolder(_folder.CreateGame());

        Assert.True(session.GameFolder!.IsReady);
        Assert.Equal(MessageSeverity.Warning, Assert.Single(session.Messages.Items).Severity);
    }

    private CoreSession CreateSession(params IShantiriModule[] modules) =>
        new(modules, new SettingsStore(Path.Combine(_folder.Path, "Data")));

    private sealed record FakeModule(string Name) : IShantiriModule
    {
        public string Description => "";
        public IReadOnlyList<string> ResearchChapters => [];
        public IReadOnlyList<ModuleFeature> Features => [];
    }
}
