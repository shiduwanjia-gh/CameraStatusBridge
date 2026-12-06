using CameraActivityMonitor.Services;
using CameraStatusBridge.Contracts;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Shared;
using dotnetCampus.Ipc.CompilerServices.GeneratedProxies;

namespace CameraStatusBridge.Plugin;

/// <summary>
/// 只读桥接服务：摄像头监控代码已合并进本程序集，
/// 这里直接读取宿主 DI 中的监控服务状态，再通过 ClassIsland IPC 暴露给外部进程。
/// </summary>
public sealed class CameraStatusBridgeService : ICameraStatusBridge, IDisposable
{
    private readonly IIpcService _ipc;
    private readonly Guid _instance = Guid.NewGuid();
    private readonly object _gate = new();
    private long _sequence;
    private string _lifecycle = "Starting";
    private bool _started;
    private bool _disposed;

    public CameraStatusBridgeService(IIpcService ipc)
    {
        _ipc = ipc;
    }

    public void Start()
    {
        if (_started || _disposed)
            return;

        _ipc.IpcProvider.CreateIpcJoint<ICameraStatusBridge>(this);
        _started = true;
        Volatile.Write(ref _lifecycle, "Ready");
    }

    public Task<string> GetHelloAsync()
    {
        var hostVersion = typeof(AppBase).Assembly.GetName().Version?.ToString() ?? "unknown";
        return Task.FromResult(CameraStatusProtocol.Encode(new CameraStatusHello(
            CameraStatusProtocol.Version,
            CameraStatusProtocol.Contract,
            _instance,
            typeof(CameraStatusBridgeService).Assembly.GetName().Version?.ToString() ?? "unknown",
            hostVersion,
            Volatile.Read(ref _lifecycle),
            ["read-only", "camera-in-use", "process-name", "bundled-camera-activity-monitor"]
        )));
    }

    public Task<string> GetSnapshotAsync()
    {
        bool inUse = false;
        bool isMonitoring = false;
        string? cameraId = null;
        string? processName = null;
        string? error = null;

        try
        {
            var service = ResolveCameraService();
            if (service is null)
            {
                error = "CameraMonitorServiceNotRegistered";
            }
            else
            {
                inUse = service.IsCameraInUse;
                isMonitoring = service.IsMonitoring;
                cameraId = service.CurrentCameraId;
                processName = service.ProcessName;
            }
        }
        catch (Exception ex)
        {
            error = ex.GetBaseException().GetType().Name;
        }

        long sequence;
        lock (_gate)
        {
            sequence = ++_sequence;
        }

        var snapshot = new CameraStatusSnapshot(
            CameraStatusProtocol.Version,
            _instance,
            Volatile.Read(ref _lifecycle),
            sequence,
            CameraStatusProtocol.Format(DateTimeOffset.UtcNow),
            inUse,
            isMonitoring,
            cameraId,
            null,
            processName,
            error);

        return Task.FromResult(CameraStatusProtocol.Encode(snapshot));
    }

    private static ICameraActivityMonitorService? ResolveCameraService()
    {
        var services = IAppHost.Host?.Services;
        if (services is null)
            return null;

        return services.GetService(typeof(ICameraActivityMonitorService)) as ICameraActivityMonitorService;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Volatile.Write(ref _lifecycle, "Stopping");
        // IpcProvider 属于 ClassIsland 本体，这里只注册服务，不负责释放。
    }
}
