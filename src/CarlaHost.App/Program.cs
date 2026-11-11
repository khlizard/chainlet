using System.IO;
using System.Text;
using System.Text.Json;
using CarlaHost.Interop;

namespace CarlaHost.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // インストール・更新・アンインストール時に Velopack が渡す引数を処理する（該当しなければ何もしない）
        Velopack.VelopackApp.Build().Run();

        if (args.Length == 2 && args[0] == "--scan-vst3")
            return ScanVst3(args[1]); // WPF のオブジェクトは一切作らない

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>VST3 の中身を読んで JSON を標準出力へ書き、すぐにプロセスを終える（アンロードでクラッシュするプラグイン対策）。</summary>
    private static int ScanVst3(string path)
    {
        bool ok;
        object payload;
        try
        {
            var classes = Vst3ClassReader.Read(path)
                .Select(c => new { name = c.Name, classId = c.ClassId, vendor = c.Vendor }).ToList();
            payload = new { ok = true, classes };
            ok = true;
        }
        catch (Exception ex)
        {
            payload = new { ok = false, error = ex.Message };
            ok = false;
        }
        using (var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
        {
            w.Write(JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            w.Flush();
        }
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }
}
