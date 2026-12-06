using CameraMonitor.Cli;
using CameraStatusBridge.TrayUi;
using Windows.Devices.Enumeration;

namespace CameraMonitor.Tray;

public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly RedDotWindow _dot;
    private readonly ContextMenuStrip _menu;
    private CameraActivityWatcher? _watcher;
    private IReadOnlyList<DeviceInformation> _devices = [];
    private string? _currentCameraId;
    private bool _exiting;
    private readonly TrayDotSettings _settings = TraySettingsStore.Load("CameraMonitor.Tray");

    public TrayApp()
    {
        _dot = new RedDotWindow(_settings.EffectiveSize, _settings.TopMost, _settings.DotX, _settings.DotY);
        _menu = new ContextMenuStrip();
        _tray = new NotifyIcon
        {
            Icon = TrayIconFactory.Create(),
            Text = "摄像头占用监控（启动中）",
            Visible = true,
            ContextMenuStrip = _menu
        };

        RebuildMenu();
        CameraActivityWatcher.Initialize();
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            _devices = devices.ToList();
            RebuildMenu();

            if (_devices.Count > 0)
                StartMonitoring(_devices[0]);
            else
                _tray.Text = "未找到摄像头";
        }
        catch (Exception ex)
        {
            _tray.Text = $"摄像头枚举失败：{ex.Message}";
        }
    }

    private void RebuildMenu()
    {
        _menu.Items.Clear();

        foreach (var device in _devices)
        {
            var item = new ToolStripMenuItem(device.Name)
            {
                Checked = device.Id == _currentCameraId
            };
            var captured = device;
            item.Click += (_, _) => StartMonitoring(captured);
            _menu.Items.Add(item);
        }

        if (_devices.Count == 0)
            _menu.Items.Add(new ToolStripMenuItem("未找到摄像头") { Enabled = false });

        _menu.Items.Add(RedDotMover.CreateMenuItem(_dot, _settings, SaveSettings));
        _menu.Items.Add(DotTopMostMenu.Build(_settings, ApplySettings));
        _menu.Items.Add(TrayAutoStart.BuildMenu("CameraMonitor.Tray"));
        _menu.Items.Add(TrayElevation.BuildMenu());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => ExitApp());
    }

    private void SaveSettings() => TraySettingsStore.Save("CameraMonitor.Tray", _settings);

    private void ApplySettings()
    {
        _dot.SetSize(_settings.EffectiveSize);
        _dot.SetTopMostMode(_settings.TopMost);
        TraySettingsStore.Save("CameraMonitor.Tray", _settings);
        RebuildMenu();
    }

    private void StartMonitoring(DeviceInformation device)
    {
        if (_exiting)
            return;

        _watcher?.Dispose();
        _watcher = null;

        _currentCameraId = device.Id;
        var watcher = new CameraActivityWatcher(device.Id);
        watcher.ActivityChanged += OnActivity;
        watcher.Start();
        _watcher = watcher;

        _tray.Text = $"监控中：{device.Name}";
        RebuildMenu();
    }

    private void OnActivity(CameraActivity activity)
    {
        if (_exiting || _dot.IsDisposed)
            return;

        if (_dot.InvokeRequired)
            _dot.BeginInvoke(new Action(() => Apply(activity)));
        else
            Apply(activity);
    }

    private void Apply(CameraActivity activity)
    {
        if (_exiting)
            return;

        _dot.SetStatusVisible(activity.InUse);
        _tray.Text = activity.InUse
            ? $"摄像头被占用：{activity.ProcessName ?? "未知进程"}"
            : "摄像头空闲";
    }

    private void ExitApp()
    {
        if (_exiting)
            return;

        _exiting = true;
        _watcher?.Dispose();
        CameraActivityWatcher.Shutdown();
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
            _watcher?.Dispose();
            CameraActivityWatcher.Shutdown();
            _tray.Dispose();
            _menu.Dispose();
            _dot.Dispose();
        }
        base.Dispose(disposing);
    }
}
