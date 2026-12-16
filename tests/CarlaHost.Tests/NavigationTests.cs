using CarlaHost.Core;

namespace CarlaHost.Tests;

public class NavigationTests
{
    [Theory]
    [InlineData("https://carlahost.example/index.html")]
    [InlineData("https://carlahost.example/")]
    [InlineData("https://CarlaHost.Example/index.html?x=1#top")]
    [InlineData("https://carlahost.example/css/app.css")]
    public void IsAppUri_AcceptsOwnPages(string uri) => Assert.True(AppNavigation.IsAppUri(new Uri(uri)));

    [Theory]
    [InlineData("https://carlahost.example.evil.com/index.html")]
    [InlineData("https://evil.com/carlahost.example/index.html")]
    [InlineData("https://evilcarlahost.example/index.html")]
    [InlineData("https://sub.carlahost.example/index.html")]
    [InlineData("http://carlahost.example/index.html")]
    [InlineData("https://carlahost.example:8443/index.html")]
    [InlineData("https://user@carlahost.example/index.html")]
    [InlineData("file:///C:/Users/me/song.wav")]
    [InlineData("https://github.com/tokage-works/chainlet")]
    public void IsAppUri_RejectsOthers(string uri) => Assert.False(AppNavigation.IsAppUri(new Uri(uri)));

    [Fact]
    public void StartUrl_IsAppUri() => Assert.True(AppNavigation.IsAppUri(new Uri(AppNavigation.StartUrl)));

    [Theory]
    [InlineData("about:blank", false, true)]
    [InlineData("about:blank", true, true)]
    [InlineData("https://carlahost.example/index.html", false, true)]
    [InlineData("data:text/html;charset=utf-8;base64,PGh0bWw+", true, true)]
    [InlineData("data:text/html;charset=utf-8;base64,PGh0bWw+", false, false)]
    [InlineData("file:///C:/Users/me/song.wav", false, false)]
    [InlineData("file:///C:/Users/me/song.wav", true, false)]
    [InlineData("https://carlahost.example.evil.com/", false, false)]
    [InlineData("about:settings", false, false)]
    [InlineData("not a uri", false, false)]
    [InlineData("", false, false)]
    public void IsAllowed(string uri, bool inlinePage, bool expected) =>
        Assert.Equal(expected, AppNavigation.IsAllowed(uri, inlinePage));
}
