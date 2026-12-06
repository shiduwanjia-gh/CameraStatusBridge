using System.Text.Json;
using CameraMonitor.Cli;
using Windows.Devices.Enumeration;

namespace CameraMonitor.Gui;

public sealed class MainForm : Form
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ComboBox _cameras = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _refresh = new() { Text = "刷新列表" };
    private readonly Button _start = new() { Text = "开始监控" };
    private readonly Button _stop = new() { Text = "停止监控" };

    private readonly Label _monitoring = new() { Text = "未监控" };
    private readonly Label _inUse = new() { Text = "否" };
    private readonly Label _process = new() { Text = "-" };
    private readonly Label _pid = new() { Text = "-" };

    private readonly CheckBox _writeFile = new() { Text = "写入状态文件" };
    private readonly TextBox _stateFile = new() { Text = "camera-state.json" };
    private readonly ListBox _log = new();

    private CameraActivityWatcher? _watcher;
    private IReadOnlyList<DeviceInformation> _devices = [];

    public MainForm()
    {
        Text = "摄像头占用监控（Media Foundation）";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(760, 560);
        MinimumSize = new Size(640, 480);

        BuildLayout();

        _refresh.Click += async (_, _) => await RefreshCamerasAsync();
        _start.Click += (_, _) => StartMonitoring();
        _stop.Click += (_, _) => StopMonitoring();
        Load += async (_, _) => await RefreshCamerasAsync();
        FormClosed += (_, _) =>
        {
            StopMonitoring();
            CameraActivityWatcher.Shutdown();
        };

        CameraActivityWatcher.Initialize();
    }

    private void BuildLayout()
    {
        var cameraGroup = new GroupBox { Text = "摄像头", Location = new Point(12, 12), Size = new Size(720, 90) };
        _cameras.Location = new Point(12, 30);
        _cameras.Size = new Size(470, 25);
        _refresh.Location = new Point(492, 28);
        _refresh.Size = new Size(90, 28);
        _start.Location = new Point(592, 28);
        _start.Size = new Size(110, 28);
        _stop.Location = new Point(592, 58);
        _stop.Size = new Size(110, 28);
        cameraGroup.Controls.AddRange([_cameras, _refresh, _start, _stop]);

        var statusGroup = new GroupBox { Text = "当前状态", Location = new Point(12, 114), Size = new Size(720, 140) };
        statusGroup.Controls.Add(LabelAt("监控状态：", 12, 32));
        statusGroup.Controls.Add(WithBounds(_monitoring, 110, 30, 560, 22));
        statusGroup.Controls.Add(LabelAt("是否被占用：", 12, 62));
        statusGroup.Controls.Add(WithBounds(_inUse, 110, 60, 560, 22));
        statusGroup.Controls.Add(LabelAt("占用进程：", 12, 92));
        statusGroup.Controls.Add(WithBounds(_process, 110, 90, 560, 22));
        statusGroup.Controls.Add(LabelAt("PID：", 12, 122));
        statusGroup.Controls.Add(WithBounds(_pid, 110, 120, 560, 22));

        var fileGroup = new GroupBox { Text = "状态文件（供其它程序轮询）", Location = new Point(12, 266), Size = new Size(720, 86) };
        _writeFile.Location = new Point(12, 32);
        _writeFile.AutoSize = true;
        _stateFile.Location = new Point(130, 29);
        _stateFile.Size = new Size(450, 25);
        fileGroup.Controls.AddRange([_writeFile, _stateFile]);
        fileGroup.Controls.Add(LabelAt("状态变化时写入 JSON：inUse / processId / processName / deviceId / observedAt", 12, 60));

        var logGroup = new GroupBox { Text = "事件日志", Location = new Point(12, 364), Size = new Size(720, 170) };
        _log.Dock = DockStyle.Fill;
        logGroup.Controls.Add(_log);

        Controls.AddRange([cameraGroup, statusGroup, fileGroup, logGroup]);
        UpdateButtons();
    }

    private static Label LabelAt(string text, int x, int y)
    {
        return new Label { Text = text, Location = new Point(x, y), AutoSize = true };
    }

    private static T WithBounds<T>(T control, int x, int y, int width, int height) where T : Control
    {
        control.Location = new Point(x, y);
        control.Size = new Size(width, height);
        return control;
    }

    private async Task RefreshCamerasAsync()
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            _devices = devices.ToList();
            _cameras.Items.Clear();
            foreach (var device in _devices)
                _cameras.Items.Add($"{device.Name}  [{device.Id}]");

            if (_cameras.Items.Count > 0)
                _cameras.SelectedIndex = 0;

            AppendLog($"已枚举摄像头：{_devices.Count} 个");
        }
        catch (Exception ex)
        {
            AppendLog($"枚举失败：{ex.Message}");
        }
    }

    private void StartMonitoring()
    {
        if (_cameras.SelectedIndex < 0 || _cameras.SelectedIndex >= _devices.Count)
        {
            AppendLog("请先选择摄像头。");
            return;
        }

        StopMonitoring();

        var device = _devices[_cameras.SelectedIndex];
        _watcher = new CameraActivityWatcher(device.Id);
        _watcher.ActivityChanged += OnActivity;
        _watcher.Start();

        _monitoring.Text = "监控中";
        AppendLog($"开始监控：{device.Name}");
        UpdateButtons();
    }

    private void StopMonitoring()
    {
        if (_watcher is null)
            return;

        _watcher.ActivityChanged -= OnActivity;
        _watcher.Dispose();
        _watcher = null;

        _monitoring.Text = "未监控";
        _inUse.Text = "否";
        _process.Text = "-";
        _pid.Text = "-";
        AppendLog("已停止监控。");
        UpdateButtons();
    }

    private void OnActivity(CameraActivity activity)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => OnActivity(activity)));
            return;
        }

        _inUse.Text = activity.InUse ? "是" : "否";
        _process.Text = activity.ProcessName ?? "-";
        _pid.Text = activity.ProcessId?.ToString() ?? "-";
        AppendLog($"{activity.ObservedAt:HH:mm:ss}  占用={activity.InUse}  PID={activity.ProcessId}  进程={activity.ProcessName}");

        if (_writeFile.Checked && !string.IsNullOrWhiteSpace(_stateFile.Text))
            WriteStateFile(_stateFile.Text, activity);
    }

    private void WriteStateFile(string path, CameraActivity activity)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporary = fullPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(activity, JsonOptions));
            File.Move(temporary, fullPath, true);
        }
        catch (Exception ex)
        {
            AppendLog($"写状态文件失败：{ex.Message}");
        }
    }

    private void AppendLog(string message)
    {
        _log.Items.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
        _log.SelectedIndex = _log.Items.Count - 1;
    }

    private void UpdateButtons()
    {
        _start.Enabled = _watcher is null;
        _stop.Enabled = _watcher is not null;
    }
}
