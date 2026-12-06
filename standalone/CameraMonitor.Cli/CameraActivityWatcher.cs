using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.MediaFoundation;

namespace CameraMonitor.Cli;

public sealed record CameraActivity(
    bool InUse,
    uint? ProcessId,
    string? ProcessName,
    string DeviceId,
    DateTimeOffset ObservedAt);

/// <summary>
/// 直接使用 Windows Media Foundation 的摄像头活动监控接口。
/// 不依赖 ClassIsland 或任何插件。
/// </summary>
public sealed class CameraActivityWatcher : IDisposable
{
    private readonly string _deviceId;
    private readonly SensorActivityCallback _callback;
    private IMFSensorActivityMonitor? _monitor;
    private bool _started;
    private bool _disposed;

    public CameraActivity Current { get; private set; }

    public event Action<CameraActivity>? ActivityChanged;

    public static void Initialize() => PInvoke.MFStartup(PInvoke.MF_VERSION, 0);

    public static void Shutdown() => PInvoke.MFShutdown();

    public CameraActivityWatcher(string deviceId)
    {
        _deviceId = deviceId;
        _callback = new SensorActivityCallback(deviceId);
        _callback.UsageChanged += OnUsageChanged;
        Current = new CameraActivity(false, null, null, deviceId, DateTimeOffset.UtcNow);
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;

        PInvoke.MFCreateSensorActivityMonitor(_callback, out _monitor);
        _monitor.Start();
        _started = true;
    }

    public void Stop()
    {
        if (!_started)
            return;

        _monitor?.Stop();
        _monitor = null;
        _started = false;
    }

    private void OnUsageChanged(bool inUse, uint? pid)
    {
        string? processName = null;
        if (pid.HasValue)
        {
            try
            {
                using var process = Process.GetProcessById((int)pid.Value);
                processName = process.ProcessName;
            }
            catch (ArgumentException)
            {
                // 进程已经退出。
            }
            catch (InvalidOperationException)
            {
                // 进程信息不可读取。
            }
        }

        Current = new CameraActivity(inUse, pid, processName, _deviceId, DateTimeOffset.UtcNow);
        ActivityChanged?.Invoke(Current);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        Stop();
        _callback.UsageChanged -= OnUsageChanged;
        _disposed = true;
    }

    private sealed class SensorActivityCallback : IMFSensorActivitiesReportCallback
    {
        private readonly string _deviceId;
        private readonly object _gate = new();

        public bool IsInUse { get; private set; }
        public event Action<bool, uint?>? UsageChanged;
        private uint? _activePid;

        public SensorActivityCallback(string deviceId)
        {
            _deviceId = deviceId;
        }

        public void OnActivitiesReport(IMFSensorActivitiesReport sensorActivitiesReport)
        {
            uint? latestPid = null;
            bool shouldNotify = false;

            lock (_gate)
            {
                try
                {
                    sensorActivitiesReport.GetActivityReportByDeviceName(_deviceId, out var deviceActivityReport);
                    deviceActivityReport.GetProcessCount(out uint count);

                    for (uint i = 0; i < count; i++)
                    {
                        deviceActivityReport.GetProcessActivity(i, out var processActivity);
                        processActivity.GetStreamingState(out BOOL streaming);
                        if (!streaming)
                            continue;

                        processActivity.GetProcessId(out uint processId);
                        latestPid = processId;
                        break;
                    }
                }
                catch (COMException ex) when ((uint)ex.HResult == 0xC00D36D5)
                {
                    // 设备当前没有活动。
                    latestPid = null;
                }

                bool inUse = latestPid.HasValue;
                if (IsInUse == inUse && _activePid == latestPid)
                    return;

                IsInUse = inUse;
                _activePid = latestPid;
                shouldNotify = true;
            }

            if (shouldNotify)
                UsageChanged?.Invoke(IsInUse, _activePid);
        }
    }
}
