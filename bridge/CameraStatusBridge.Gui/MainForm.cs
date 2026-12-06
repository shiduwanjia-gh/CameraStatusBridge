using System.Text.Json;
using CameraStatusBridge.Contracts;
using ClassIsland.Shared.IPC;
using dotnetCampus.Ipc.CompilerServices.GeneratedProxies;

namespace CameraStatusBridge.Gui;

public sealed class MainForm : Form
{
    private readonly Button _refresh = new() { Text = "刷新状态" };
    private readonly Button _hello = new() { Text = "握手信息" };
    private readonly CheckBox _auto = new() { Text = "自动刷新（1 秒）" };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    private readonly Label _connection = new() { Text = "未连接" };
    private readonly Label _inUse = new() { Text = "-" };
    private readonly Label _monitoring = new() { Text = "-" };
    private readonly Label _cameraId = new() { Text = "-" };
    private readonly Label _process = new() { Text = "-" };
    private readonly Label _pid = new() { Text = "-" };
    private readonly Label _sequence = new() { Text = "-" };
    private readonly Label _observedAt = new() { Text = "-" };
    private readonly Label _error = new() { Text = "-" };
    private readonly TextBox _helloText = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both };

    private bool _refreshing;

    public MainForm()
    {
        Text = "摄像头状态桥接读取器";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(720, 560);
        MinimumSize = new Size(600, 480);

        BuildLayout();

        _refresh.Click += async (_, _) => await RefreshAsync();
        _hello.Click += async (_, _) => await HelloAsync();
        _auto.CheckedChanged += (_, _) => _timer.Enabled = _auto.Checked;
        _timer.Tick += async (_, _) => await RefreshAsync();
        Load += async (_, _) => await RefreshAsync();
    }

    private void BuildLayout()
    {
        var controlGroup = new GroupBox { Text = "连接", Location = new Point(12, 12), Size = new Size(680, 78) };
        _refresh.Location = new Point(12, 28);
        _refresh.Size = new Size(100, 28);
        _hello.Location = new Point(122, 28);
        _hello.Size = new Size(100, 28);
        _auto.Location = new Point(240, 30);
        _auto.AutoSize = true;
        controlGroup.Controls.AddRange([_refresh, _hello, _auto, _connection]);
        _connection.Location = new Point(12, 60);
        _connection.AutoSize = true;

        var statusGroup = new GroupBox { Text = "ClassIsland 桥接状态", Location = new Point(12, 102), Size = new Size(680, 260) };
        AddRow(statusGroup, "摄像头是否被占用：", _inUse, 30);
        AddRow(statusGroup, "是否正在监控：", _monitoring, 60);
        AddRow(statusGroup, "摄像头 ID：", _cameraId, 90);
        AddRow(statusGroup, "占用进程名：", _process, 120);
        AddRow(statusGroup, "占用 PID：", _pid, 150);
        AddRow(statusGroup, "序号：", _sequence, 180);
        AddRow(statusGroup, "采样时间：", _observedAt, 210);
        AddRow(statusGroup, "错误：", _error, 240);

        var helloGroup = new GroupBox { Text = "握手信息", Location = new Point(12, 374), Size = new Size(680, 158) };
        _helloText.Dock = DockStyle.Fill;
        helloGroup.Controls.Add(_helloText);

        Controls.AddRange([controlGroup, statusGroup, helloGroup]);
    }

    private static void AddRow(Control parent, string title, Label value, int y)
    {
        parent.Controls.Add(new Label { Text = title, Location = new Point(12, y), AutoSize = true });
        value.Location = new Point(160, y);
        value.Size = new Size(500, 22);
        parent.Controls.Add(value);
    }

    private async Task RefreshAsync()
    {
        if (_refreshing)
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

            _connection.Text = "已连接";
            _inUse.Text = GetBool(root, "inUse") ? "是" : "否";
            _monitoring.Text = GetBool(root, "isMonitoring") ? "是" : "否";
            _cameraId.Text = GetString(root, "cameraId") ?? "-";
            _process.Text = GetString(root, "processName") ?? "-";
            _pid.Text = GetUInt32(root, "processId")?.ToString() ?? "-";
            _sequence.Text = GetInt64(root, "sequence").ToString();
            _observedAt.Text = GetString(root, "observedAt") ?? "-";
            _error.Text = GetString(root, "error") ?? "-";
        }
        catch (Exception ex)
        {
            _connection.Text = "连接失败：ClassIsland 未运行或桥接插件未加载";
            _inUse.Text = _monitoring.Text = _cameraId.Text = _process.Text = "-";
            _pid.Text = _sequence.Text = _observedAt.Text = "-";
            _error.Text = ex.GetBaseException().GetType().Name;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task HelloAsync()
    {
        try
        {
            var client = new IpcClient();
            using var provider = client.Provider;
            await client.Connect().WaitAsync(TimeSpan.FromSeconds(4));
            var bridge = provider.CreateIpcProxy<ICameraStatusBridge>(client.PeerProxy!);
            _helloText.Text = await bridge.GetHelloAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            _helloText.Text = ex.GetBaseException().ToString();
        }
    }

    private static bool GetBool(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    private static string? GetString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static long GetInt64(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result)
            ? result
            : 0;
    }

    private static uint? GetUInt32(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var result))
            return result;
        return null;
    }
}
