using System.Runtime.CompilerServices;
using CarlaHost.Core;

namespace CarlaHost.Tests;

internal static class TestSetup
{
    /// <summary>リポジトリのルート（CarlaHost.slnx のあるフォルダ）。</summary>
    public static readonly string Root = FindRoot();

    public static string I18nFolder => Path.Combine(Root, "src", "CarlaHost.App", "wwwroot", "i18n");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "CarlaHost.slnx"))) return dir.FullName;
        throw new InvalidOperationException("リポジトリのルート（CarlaHost.slnx）が見つからない");
    }

    /// <summary>メッセージの文言を確かめるテストのため、アプリと同じ文言ファイルを読み、日本語にしておく。</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        Strings.Load(I18nFolder);
        Strings.Use("ja");
    }
}
