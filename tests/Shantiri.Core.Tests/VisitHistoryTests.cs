using Xunit;

namespace Shantiri.Core.Tests;

public sealed class VisitHistoryTests
{
    [Fact]
    public void Goes_back_and_forward()
    {
        var history = new VisitHistory<string>("a");
        history.Visit("b");
        history.Visit("c");

        Assert.Equal("b", history.GoBack());
        Assert.Equal("a", history.GoBack());
        Assert.False(history.CanGoBack);
        Assert.Equal("a", history.GoBack());
        Assert.Equal("b", history.GoForward());
        Assert.True(history.CanGoForward);
    }

    [Fact]
    public void New_place_replaces_the_places_ahead()
    {
        var history = new VisitHistory<string>("a");
        history.Visit("b");
        history.GoBack();
        history.Visit("c");

        Assert.False(history.CanGoForward);
        Assert.Equal("a", history.GoBack());
    }

    [Fact]
    public void Same_place_is_not_repeated_and_can_be_updated()
    {
        var history = new VisitHistory<string>("a");
        history.Visit("a");
        Assert.False(history.CanGoBack);

        history.Update("a, zaznaczony plik");
        history.Visit("b");
        Assert.Equal("a, zaznaczony plik", history.GoBack());
    }

    [Fact]
    public void Clear_leaves_the_current_place()
    {
        var history = new VisitHistory<string>("a");
        history.Visit("b");
        history.Visit("c");
        history.GoBack();
        history.Clear();

        Assert.Equal(("b", false, false), (history.Current, history.CanGoBack, history.CanGoForward));
    }

    [Fact]
    public void Oldest_places_are_forgotten()
    {
        var history = new VisitHistory<string>("start");
        for (var i = 0; i < VisitHistory<string>.MaxPlaces + 300; i++)
            history.Visit($"{i}");
        while (history.CanGoBack)
            history.GoBack();

        Assert.Equal("300", history.Current);
    }
}
