using System.Text.Json;
using System.Text.RegularExpressions;
using CarlaHost.Core;
using Microsoft.Web.WebView2.Core;

namespace CarlaHost.App;

/// <summary>BRIDGE.md の JSON プロトコルを EngineService に橋渡しする。</summary>
public sealed class Bridge
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly EngineService _service;
    private CoreWebView2? _core;

    public Bridge(EngineService service)
    {
        _service = service;
        _service.EventRaised += OnEvent;
    }

    public void Attach(CoreWebView2 core)
    {
        _core = core;
        core.WebMessageReceived += OnMessage;
    }

    public void Detach()
    {
        _service.EventRaised -= OnEvent;
        if (_core is not null) _core.WebMessageReceived -= OnMessage;
        _core = null;
    }

    private void Post(object message)
    {
        if (_core is null) return;
        try { _core.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json)); }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void OnEvent(string name, object? data)
        => Post(new Dictionary<string, object?> { ["type"] = "event", ["name"] = name, ["data"] = data });

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement id = default;
        bool hasId = false;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (root.TryGetProperty("id", out var idEl)) { id = idEl.Clone(); hasId = true; }
            string cmd = root.TryGetProperty("cmd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            JsonElement args = root.TryGetProperty("args", out var a) ? a.Clone() : default;
            object? result = await Dispatch(cmd, args);
            if (hasId) Post(new Dictionary<string, object?> { ["type"] = "reply", ["id"] = id, ["ok"] = true, ["result"] = result });
        }
        catch (Exception ex)
        {
            AppLog.Error("コマンドの失敗: " + ex.Message);
            if (hasId) Post(new Dictionary<string, object?> { ["type"] = "reply", ["id"] = id, ["ok"] = false, ["error"] = ex.Message });
        }
    }

    private async Task<object?> Dispatch(string cmd, JsonElement a)
    {
        switch (cmd)
        {
            case "getState": return _service.GetState();
            case "listDrivers": return _service.ListDrivers();
            case "getDeviceInfo": return _service.GetDeviceInfo(Int(a, "driverIndex"), Str(a, "device"));
            case "applyAudioSettings":
                return _service.ApplyAudioSettings(new AppSettings
                {
                    Driver = Str(a, "driver"),
                    Device = Str(a, "device"),
                    SampleRate = InRange(NullableInt(a, "sampleRate"), AppSettings.MinSampleRate, AppSettings.MaxSampleRate, "サンプルレート"),
                    BufferSize = InRange(NullableInt(a, "bufferSize"), AppSettings.MinBufferSize, AppSettings.MaxBufferSize, "バッファサイズ"),
                    OscEnabled = Bool(a, "oscEnabled"),
                    OscTcpPort = Port(a, "oscTcpPort"),
                    OscUdpPort = Port(a, "oscUdpPort"),
                    OscAllowRemote = Bool(a, "oscAllowRemote"),
                    ClientName = ClientName(Str(a, "clientName")),
                });
            case "setAudioRouting":
                return _service.SetAudioRouting(NonNegInt(a, "inputLeft"), NonNegInt(a, "inputRight"),
                    NonNegInt(a, "outputLeft"), NonNegInt(a, "outputRight"));
            case "setTheme": return _service.SetTheme(Str(a, "theme"));
            case "setRackActive": _service.SetRackActive(Str(a, "target"), Bool(a, "active")); return null;
            case "clearXruns": _service.ClearXruns(); return null;
            case "openDocument": _service.OpenDocument(Str(a, "name")); return null;
            case "listPluginFiles": return await _service.ListPluginFilesAsync();
            case "setPluginFolders":
                return _service.SetPluginFolders(Prop(a, "folders").EnumerateArray().Select(x => x.GetString() ?? ""));
            case "browseFolder": return _service.BrowseFolder();
            case "addPlugin": return _service.AddPlugin(Str(a, "path"), Str(a, "type"), OptStr(a, "label"));
            case "addPluginFromDialog": return _service.AddPluginFromDialog();
            case "removePlugin": return _service.RemovePlugin(Int(a, "pluginId"));
            case "movePlugin": return _service.MovePlugin(Int(a, "pluginId"), Int(a, "toIndex"));
            case "setParameter":
                return new { text = _service.SetParameter(Int(a, "pluginId"), Int(a, "paramId"), Float(a, "value")) };
            case "setActive": _service.SetActive(Int(a, "pluginId"), Bool(a, "active")); return null;
            case "setVolume": _service.SetVolume(Int(a, "pluginId"), Float(a, "value")); return null;
            case "setDryWet": _service.SetDryWet(Int(a, "pluginId"), Float(a, "value")); return null;
            case "showPluginUi": _service.ShowPluginUi(Int(a, "pluginId"), Bool(a, "show")); return null;
            case "saveProject": return _service.SaveProject(a.ValueKind == JsonValueKind.Object && Bool(a, "saveAs"));
            case "openProject": return _service.OpenProject();
            case "newProject": return _service.NewProject();
            default: throw new InvalidOperationException("未知のコマンド: " + cmd);
        }
    }

    private static JsonElement Prop(JsonElement a, string name)
    {
        if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty(name, out var v))
            throw new ArgumentException("引数がありません: " + name);
        return v;
    }

    private static int Int(JsonElement a, string n) => (int)Math.Round(Prop(a, n).GetDouble());
    private static int NonNegInt(JsonElement a, string n)
    {
        int v = Int(a, n);
        if (v < 0) throw new ArgumentException("0 以上を指定してください: " + n);
        return v;
    }
    private static float Float(JsonElement a, string n)
    {
        float v = (float)Prop(a, n).GetDouble();
        if (!float.IsFinite(v)) throw new ArgumentException("値が大きすぎます: " + n);
        return v;
    }

    private static int Port(JsonElement a, string n)
    {
        int v = Int(a, n);
        if (v is < 0 or > 65535) throw new ArgumentException("OSC のポートは 0〜65535 で指定してください（0 は空いている番号を使う）");
        return v;
    }

    private static int? InRange(int? v, int min, int max, string label)
    {
        if (v is { } x && (x < min || x > max)) throw new ArgumentException($"{label}は {min}〜{max} で指定してください");
        return v;
    }

    /// <summary>クライアント名は OSC アドレスの先頭（/名前/...）になるので、英数字と _ - だけ。空は既定。</summary>
    private static string ClientName(string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !AppSettings.IsValidClientName(name))
            throw new ArgumentException("クライアント名は半角の英数字と _ - だけで、64 文字までにしてください");
        return name;
    }
    private static bool Bool(JsonElement a, string n) => Prop(a, n).GetBoolean();
    private static string Str(JsonElement a, string n) => Prop(a, n).GetString() ?? "";

    /// <summary>省略可能な文字列。無い・null・空文字は null。</summary>
    private static string? OptStr(JsonElement a, string n)
        => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String
            && v.GetString() is { Length: > 0 } s ? s : null;

    private static int? NullableInt(JsonElement a, string n)
        => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(v.GetDouble()) : null;
}
