using Xunit;

namespace Shantiri.Core.Tests;

public class CoreSessionTests
{
    [Fact]
    public void Keeps_modules_in_the_given_order()
    {
        var session = new CoreSession([new FakeModule("B"), new FakeModule("A")]);

        Assert.Equal(["B", "A"], session.Modules.Select(m => m.Name));
    }

    [Fact]
    public void Rejects_the_same_module_twice()
    {
        Assert.Throws<ArgumentException>(() => new CoreSession([new FakeModule("Files"), new FakeModule("files")]));
    }

    [Fact]
    public void Version_has_no_commit_suffix()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", ProductInfo.Version);
    }

    private sealed record FakeModule(string Name) : IShantiriModule
    {
        public string Description => "";
        public IReadOnlyList<string> ResearchChapters => [];
    }
}
