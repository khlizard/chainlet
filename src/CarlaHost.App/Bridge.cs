using System.Text.Json;
using CarlaHost.Core;
using static CarlaHost.Core.BridgeArgs;
using Microsoft.Web.WebView2.Core;

namespace CarlaHost.App;

/// <summary>BRIDGE.md の JSON プロトコルを EngineService に橋渡しする。</summary>
public sealed class Bridge
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly EngineService _service;
    private CoreWebView2? _core;

    /// <summary>画面がメニューの状態を決めた。</summary>
    public event Action<MenuState>? MenuChanged;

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

    /// <summary>メインメニューで選ばれた項目を画面に渡す。</summary>
    public void SendMenu(string command, string? value) => OnEvent("menu", new { command, value });

    private void OnEvent(string name, object? data)
        => Post(new Dictionary<string, object?> { ["type"] = "event", ["name"] = name, ["data"] = data });

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement id = default;
        bool hasId = false;
        string cmd = "";
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (root.TryGetProperty("id", out var idEl)) { id = idEl.Clone(); hasId = true; }
            cmd = root.TryGetProperty("cmd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            JsonElement args = root.TryGetProperty("args", out var a) ? a.Clone() : default;
            object? result = await Dispatch(cmd, args);
            if (hasId) Post(new Dictionary<string, object?> { ["type"] = "reply", ["id"] = id, ["ok"] = true, ["result"] = result });
        }
        catch (Exception ex)
        {
            if (IsExpected(ex)) AppLog.Error("コマンドの失敗: " + ex.Message);
            else AppLog.Error("コマンドの失敗: " + cmd, ex);
            if (hasId) Post(new Dictionary<string, object?> { ["type"] = "reply", ["id"] = id, ["ok"] = false, ["error"] = ErrorText(ex) });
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
                    SampleRate = InRange(NullableInt(a, "sampleRate"), AppSettings.MinSampleRate, AppSettings.MaxSampleRate, Strings.T("audio.sampleRate")),
                    BufferSize = InRange(NullableInt(a, "bufferSize"), AppSettings.MinBufferSize, AppSettings.MaxBufferSize, Strings.T("audio.bufferSize")),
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
            case "setLanguage": return _service.SetLanguage(Str(a, "language"));
            case "setMenu":
                MenuChanged?.Invoke(new MenuState(Bool(a, "canOperate"), Bool(a, "canAbout"), Str(a, "theme"), Str(a, "language")));
                return null;
            case "setRackActive": _service.SetRackActive(Str(a, "target"), Bool(a, "active")); return null;
            case "clearXruns": _service.ClearXruns(); return null;
            case "openDocument": _service.OpenDocument(Str(a, "name")); return null;
            case "openLink": _service.OpenLink(Str(a, "name")); return null;
            case "applyUpdate": _service.ApplyUpdate(); return null;
            case "listPluginFiles": return await _service.ListPluginFilesAsync();
            case "setPluginFolders":
                return _service.SetPluginFolders(StrArray(a, "folders"));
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
            default: throw new InvalidOperationException(Strings.T("error.unknownCommand", ("command", cmd)));
        }
    }
}
