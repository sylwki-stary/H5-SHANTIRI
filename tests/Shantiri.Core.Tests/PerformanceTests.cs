using System.Numerics;
using Xunit;

namespace Shantiri.Core.Tests;

public sealed class PerformanceTests
{
    [Fact]
    public void Graphics_settings_reach_the_renderer_and_stay_on_disk()
    {
        using var folder = new TemporaryFolder();
        var renderer = new Renderer();
        var session = new CoreSession([], new(folder.Path), renderer: renderer);
        Assert.Equal(new(), renderer.Settings);

        session.Graphics = session.Graphics with { Card = "10DE:2204:00000000", Smoothing = 8, Detail = 2, ShadowSide = 4096 };
        Assert.Equal(session.Graphics, renderer.Settings);

        var next = new Renderer();
        Assert.Equal(session.Graphics, new CoreSession([], new(folder.Path), renderer: next).Graphics);
        Assert.Equal(session.Graphics, next.Settings);
    }

    [Theory]
    [InlineData(CacheSize.Automatic, 2, 1)]
    [InlineData(CacheSize.Automatic, 32, 8)]
    [InlineData(CacheSize.Automatic, 1024, 32)]
    [InlineData(CacheSize.Large, 32, 16)]
    [InlineData(CacheSize.Small, 64, 1)]
    public void Cache_grows_with_the_memory_of_the_computer(CacheSize size, long gigabytes, int times) =>
        Assert.Equal(times, CacheBudget.Find(size, gigabytes * GraphicsCard.Gigabyte));

    private sealed class Renderer : IModelRenderer, IGraphicsOptions
    {
        public GraphicsSettings Settings { get; set; } = new() { Smoothing = -1 };
        public string? CurrentCard => null;
        public IReadOnlyList<GraphicsCard> FindCards() => [];
        public string? TellSystem(GraphicsCard? card) => null;
        public TextureImage Draw(ModelContent model, ModelView view) => throw new NotSupportedException();
        public SceneObject? Find(SceneContent scene, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) => null;
        public ModelHit? Find(ModelContent model, SceneCamera camera, ModelPose? pose, Vector2 point, float aspect) => null;
        public void Dispose()
        {
        }
    }
}
