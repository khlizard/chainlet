using CarlaHost.Core;

namespace CarlaHost.Tests;

/// <summary>右クリックメニューの絞り込み。項目の並びは WebView2 が実際に渡したもの（「|」は区切り線）。</summary>
public class ContextMenuFilterTests
{
    private const string Page = "back,forward,reload,|,saveAs,print,|,moreTools";
    private const string Input = "emoji,|,other,|,undo,redo,|,cut,copy,paste,pasteAndMatchStyle,selectAll,|,other,|,moreTools";
    private const string InputSelected = "emoji,|,other,|,cut,copy,paste,pasteAndMatchStyle,selectAll,|,print,|,other,moreTools";
    private const string Selected = "copy,copyLinkToHighlight,print,|,moreTools";

    private static string Filter(string menu, bool editing, bool allowInspect = false)
    {
        var items = menu.Split(',').Select(s => s == "|" ? null : s).ToList();
        return string.Join(",", ContextMenuFilter.Keep(items, editing, allowInspect).Select(i => items[i] ?? "|"));
    }

    [Theory]
    [InlineData(Page, false, "")]
    [InlineData(Input, true, "undo,redo,|,cut,copy,paste,pasteAndMatchStyle,selectAll")]
    [InlineData(InputSelected, true, "cut,copy,paste,pasteAndMatchStyle,selectAll")]
    [InlineData(Selected, true, "copy")]
    [InlineData(Selected, false, "")]
    public void Keep_LeavesOnlyEditItems(string menu, bool editing, string expected) =>
        Assert.Equal(expected, Filter(menu, editing));

    [Theory]
    [InlineData("|,|,copy,|,|,print,|,paste,|", "copy,|,paste")]
    [InlineData("|,|", "")]
    public void Keep_DropsEdgeAndDoubledSeparators(string menu, string expected) =>
        Assert.Equal(expected, Filter(menu, editing: true));

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "inspectElement")]
    public void Keep_ShowsInspectOnlyWhenAllowed(bool allowInspect, string expected) =>
        Assert.Equal(expected, Filter(Page + ",|,inspectElement", editing: false, allowInspect));
}
