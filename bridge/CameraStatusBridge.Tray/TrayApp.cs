using System.Text.Json;
using CameraStatusBridge.Contracts;
using CameraStatusBridge.TrayUi;
using ClassIsland.Shared.IPC;
using dotnetCampus.Ipc.CompilerServices.GeneratedProxies;

namespace CameraStatusBridge.Tray;

public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly RedDotWindow _dot;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    private bool _refreshing;
    private bool _exiting;
    private readonly TrayDotSettings _settings = TraySettingsStore.Load("CameraStatusBridge.Tray");

    public TrayApp()
    {
        _dot = new RedDotWindow(_settings.EffectiveSize, _settings.TopMost, _settings.DotX, _settings.DotY);
        _menu = new ContextMenuStrip();
        RebuildMenu();

        _tray = new NotifyIcon
        {
            Icon = TrayIconFactory.Create(),
            Text = "摄像头状态桥接（连接中）",
            Visible = true,
            ContextMenuStrip = _menu
        };

        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
    }

    private void RebuildMenu()
    {
        _menu.Items.Clear();
        _menu.Items.Add("立即刷新", null, async (_, _) => await RefreshAsync());
        _menu.Items.Add(RedDotMover.CreateMenuItem(_dot, _settings, SaveSettings));
        _menu.Items.Add(DotTopMostMenu.Build(_settings, ApplySettings));
        _menu.Items.Add(TrayAutoStart.BuildMenu("CameraStatusBridge.Tray"));
        _menu.Items.Add(TrayElevation.BuildMenu());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => ExitApp());
    }

    private void SaveSettings() => TraySettingsStore.Save("CameraStatusBridge.Tray", _settings);

    private void ApplySettings()
    {
        _dot.SetSize(_settings.EffectiveSize);
        _dot.SetTopMostMode(_settings.TopMost);
        TraySettingsStore.Save("CameraStatusBridge.Tray", _settings);
        RebuildMenu();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing || _exiting)
            return;

        _refreshing = true;
        try
        {
            var client = new IpcClient();
            using var provider = client.Provider;
            await client.Connect().WaitAsync(TimeSpan.FromSeconds(4));
            var bridge = provider.CreateIpcProxy<ICameraStatusBridge>(client.PeerProxy!);
            var json = await bridge.GetSnapshotAsync().WaitAsync(TimeSpan.FromSeconds(3));

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var inUse = root.TryGetProperty("inUse", out var value) && value.ValueKind == JsonValueKind.True;
            var processName = GetString(root, "processName");

            _dot.SetStatusVisible(inUse);
            _tray.Text = inUse
                ? $"摄像头被占用：{processName ?? "未知进程"}"
                : "摄像头空闲";
        }
        catch (Exception)
        {
            _dot.SetStatusVisible(false);
            _tray.Text = "ClassIsland 未连接或桥接插件未加载";
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static string? GetString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private void ExitApp()
    {
        if (_exiting)
            return;

        _exiting = true;
        _timer.Stop();
        _timer.Dispose();
        _dot.SetStatusVisible(false);
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _dot.Dispose();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_exiting)
        {
            _exiting = true;
            _timer.Stop();
            _timer.Dispose();
            _tray.Dispose();
            _menu.Dispose();
            _dot.Dispose();
        }
        base.Dispose(disposing);
    }
}
