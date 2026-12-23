using Xunit;

namespace Shantiri.Engine.Tests;

public class ProductInfoTests
{
    [Fact]
    public void Version_has_no_commit_suffix()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", ProductInfo.Version);
    }
}
