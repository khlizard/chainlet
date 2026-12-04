using CarlaHost.Core;

namespace CarlaHost.Tests;

public class WindowFitTests
{
    [Fact]
    public void Fit_KeepsDefaultSizeOnLargeScreen() =>
        Assert.Equal((1200d, 760d, 960d, 600d), WindowFit.Fit(1200, 760, 960, 600, 1920, 1040));

    [Fact]
    public void Fit_ShrinksToWorkAreaOnSmallLaptop()
    {
        // 1366×768 で、タスクバーを除いた高さが 720
        var (w, h, minW, minH) = WindowFit.Fit(1200, 760, 960, 600, 1366, 720);
        Assert.Equal(1200, w);
        Assert.Equal(720 - WindowFit.Margin * 2, h);
        Assert.Equal((960d, 600d), (minW, minH));
    }

    [Fact]
    public void Fit_LowersMinimumWhenScreenIsSmallerThanIt()
    {
        // 拡大率を上げた小さい画面（1280×720 の 150% など）
        var (w, h, minW, minH) = WindowFit.Fit(1200, 760, 960, 600, 853, 440);
        Assert.Equal(853 - WindowFit.Margin * 2, w);
        Assert.Equal(440 - WindowFit.Margin * 2, h);
        Assert.Equal(w, minW);
        Assert.Equal(h, minH);
    }
}
