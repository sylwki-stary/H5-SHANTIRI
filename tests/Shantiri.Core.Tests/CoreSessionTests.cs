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
    public void Sharp_textures_are_remembered_next_to_the_game_folder()
    {
        var game = _folder.CreateGame();
        var session = CreateSession();
        Assert.False(session.SharpTextures);
        session.SharpTextures = true;
        session.SetGameFolder(game);

        var next = CreateSession();
        Assert.True(next.SharpTextures);
        next.SharpTextures = false;
        Assert.Equal((false, game), (CreateSession().SharpTextures, CreateSession().GameFolder?.Path));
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

    [Fact]
    public async Task Library_is_loaded_for_a_good_folder_and_removed_with_it()
    {
        var library = new FakeLibrary(["Pominięto zly.pak"]);
        var session = CreateSession(new FakeReader(() => library));

        session.SetGameFolder(_folder.CreateGame());
        await session.LibraryLoading;
        Assert.Same(library, session.Library);
        Assert.Equal("Pominięto zly.pak", Assert.Single(session.Messages.Items).Text);

        session.SetGameFolder(null);
        await session.LibraryLoading;
        Assert.Null(session.Library);
        Assert.DoesNotContain(session.Messages.Items, message => message.Text.Contains("zly.pak"));
    }

    [Fact]
    public async Task Failed_reading_is_reported_instead_of_a_crash()
    {
        var session = CreateSession(new FakeReader(() => throw new IOException("dysk")));

        session.SetGameFolder(_folder.CreateGame());
        await session.LibraryLoading;

        Assert.Null(session.Library);
        Assert.Contains("dysk", Assert.Single(session.Messages.Items).Text);
    }

    [Fact]
    public async Task Links_replace_the_library_after_it_can_already_be_browsed()
    {
        var linked = new FakeLibrary([]);
        using var release = new ManualResetEventSlim();
        var plain = new FakeLibrary(["Pominięto zly.pak"]) { CreateLinks = () => { release.Wait(); return linked; } };
        var session = CreateSession(new FakeReader(() => plain));
        var shown = new TaskCompletionSource();
        session.PropertyChanged += (_, _) =>
        {
            if (session.AreLinksLoading)
                shown.TrySetResult();
        };

        session.SetGameFolder(_folder.CreateGame());
        await shown.Task;
        Assert.Same(plain, session.Library);

        release.Set();
        await session.LibraryLoading;
        Assert.Same(linked, session.Library);
        Assert.False(session.AreLinksLoading);
        Assert.Single(session.Messages.Items);
    }

    [Fact]
    public async Task Failed_links_leave_the_library_usable()
    {
        var plain = new FakeLibrary([]) { CreateLinks = () => throw new IOException("dysk") };
        var session = CreateSession(new FakeReader(() => plain));

        session.SetGameFolder(_folder.CreateGame());
        await session.LibraryLoading;

        Assert.Same(plain, session.Library);
        Assert.False(session.AreLinksLoading);
        Assert.Contains("dysk", Assert.Single(session.Messages.Items).Text);
    }

    [Fact]
    public async Task Chosen_version_changes_only_the_preview_and_survives_a_refresh()
    {
        var file = new ResourceFile("Units/Imp.dds", ResourceKind.Texture,
            [new(new("mod.h5u", "mod.h5u", ResourceSourceKind.Extra), 2, 10), new(new("data.pak", "data.pak", ResourceSourceKind.Archive), 1, 10)]);
        var library = new FakeLibrary([]) { KnownFile = file };
        var session = CreateSession(new FakeReader(() => library));
        session.SetGameFolder(_folder.CreateGame());
        await session.LibraryLoading;
        Assert.Same(library, session.PreviewLibrary);

        session.ChooseVersion(file, file.Versions[1]);
        session.RefreshGameFolder();
        await session.LibraryLoading;

        Assert.Same(library, session.Library);
        Assert.Equal("data.pak", session.PreviewLibrary!.GetFile(file.Path)!.Shown.Source.Name);
        Assert.Equal(1, session.ChosenVersions);
        Assert.Equal(MessageSeverity.Info, Assert.Single(session.Messages.Items).Severity);

        session.ChooseVersion(file, file.Winner);
        Assert.Same(library, session.PreviewLibrary);
        Assert.Empty(session.Messages.Items);

        session.ChooseVersion(file, file.Versions[1]);
        session.SetGameFolder(null);
        Assert.Equal(0, session.ChosenVersions);
        Assert.DoesNotContain(session.Messages.Items, message => message.Severity == MessageSeverity.Info);
    }

    private CoreSession CreateSession(IResourceReader reader) =>
        new([], new SettingsStore(Path.Combine(_folder.Path, "Data")), reader);

    private sealed class FakeReader(Func<IResourceLibrary> load) : IResourceReader
    {
        public IResourceLibrary Load(GameFolder game, CancellationToken cancellation) => load();
    }

    private sealed record FakeLibrary(IReadOnlyList<string> Problems) : IResourceLibrary
    {
        public IReadOnlyList<ResourceSource> Sources => [];
        public IReadOnlyList<ResourceFile> Files => [];
        public IReadOnlyList<string> GetFolders(ResourceSource? source, string folder) => [];
        public ResourceResult Find(ResourceQuery query, CancellationToken cancellation) => throw new NotSupportedException();
        public Stream Open(ResourceFile file, ResourceVersion version) => throw new NotSupportedException();
        public ResourceFile? KnownFile { get; init; }
        public ResourceFile? GetFile(string path) => KnownFile?.Path == path ? KnownFile : null;
        public IResourceLibrary WithVersions(IReadOnlyDictionary<string, ResourceVersion> versions) =>
            this with { KnownFile = KnownFile! with { Chosen = versions.GetValueOrDefault(KnownFile.Path) } };
        public ResourceObject ReadObject(ResourceFile file, string? id) => throw new NotSupportedException();
        public ResourceObject? ReadObject(ResourceField? field) => null;
        public IReadOnlyList<ObjectVariant> FindVariants(ResourceObject source) => [];
        public ModelContent? ReadModel(ResourceFile file, ResourceObject source, bool underground) => null;
        public IReadOnlyList<ModelAnimation> FindAnimations(ResourceFile file, ResourceObject source) => [];
        public AnimationContent ReadAnimation(ModelAnimation animation, IReadOnlyList<EffectPart>? parts) => throw new NotSupportedException();
        public EffectBlocks? ReadEffect(ResourceObject source, string name) => throw new NotSupportedException();
        public SceneLight ReadLight(ResourceFile file) => SceneLight.Default;
        public void SaveCopy(ResourceFile file, ResourceVersion version, string path) => throw new NotSupportedException();
        public CopySummary SaveCopies(ResourceSource? source, string folder, string target, IProgress<int>? progress, CancellationToken cancellation) => throw new NotSupportedException();
        public ResourceContent? ReadContent(ResourceFile file, int textureSize) => null;
        public GameSound? ReadSound(ResourceFile file, ResourceObject? source) => null;
        public SceneSounds ReadSceneSounds(SceneContent scene) => new([], [], [], []);
        public SceneObjectFacts ReadSceneObject(SceneObject source) => throw new NotSupportedException();
        public ResourceFile? FindTexture(ResourceObject source) => null;
        public ModSummary SaveMod(string path, ResourceFile file, IReadOnlyList<ClipEffect> effects) => throw new NotSupportedException();
        public IReadOnlyList<FileLink> ReadLinks(ResourceFile file) => throw new NotSupportedException();
        public byte[] ReplaceLink(ResourceFile file, string place, ResourceFile? target, string type) => throw new NotSupportedException();
        public IResourceLibrary WithFiles(IReadOnlyDictionary<string, byte[]> files) => throw new NotSupportedException();
        public ImportedFile ImportFile(string path, string type, ResourceFile? old, Func<byte[], TextureImage>? decode, float scale) => throw new NotSupportedException();
        public ImportedFile CreateAnimationSet(ResourceFile clip, IReadOnlyList<string> names) => throw new NotSupportedException();
        public ResourceVersion? FindOriginal(ResourceFile file) => null;
        public MapObjectFiles CreateMapObject(MapObjectDesign design) => throw new NotSupportedException();
        public MapObjectFiles SaveMapObject(string path, MapObjectDesign design) => throw new NotSupportedException();
        public Func<IResourceLibrary>? CreateLinks { get; init; }
        public IResourceLibrary WithLinks(CancellationToken cancellation) => CreateLinks?.Invoke() ?? this;
        public bool HasLinks => false;
        public IReadOnlyList<ResourceFile> GetUsers(ResourceFile file) => [];
        public IReadOnlyList<string> GetMissing(ResourceFile file) => [];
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
