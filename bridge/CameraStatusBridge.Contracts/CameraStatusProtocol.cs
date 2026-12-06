using System.Text.Json;
using System.Text.Json.Serialization;
using dotnetCampus.Ipc.CompilerServices.Attributes;

namespace CameraStatusBridge.Contracts;

/// <summary>
/// 外部程序通过 ClassIsland 的 IPC 读取摄像头状态时使用的最小只读契约。
/// </summary>
[IpcPublic(IgnoresIpcException = false, Timeout = 2000)]
public interface ICameraStatusBridge
{
    Task<string> GetHelloAsync();
    Task<string> GetSnapshotAsync();
}

public sealed record CameraStatusHello(
    int ProtocolVersion,
    string Contract,
    Guid BridgeInstanceId,
    string PluginVersion,
    string ClassIslandVersion,
    string Lifecycle,
    string[] Capabilities);

public sealed record CameraStatusSnapshot(
    int ProtocolVersion,
    Guid BridgeInstanceId,
    string Lifecycle,
    long Sequence,
    string ObservedAt,
    bool InUse,
    bool IsMonitoring,
    string? CameraId,
    uint? ProcessId,
    string? ProcessName,
    string? Error);

public static class CameraStatusProtocol
{
    public const int Version = 1;
    public const int MaxBytes = 64 * 1024;
    public const string Contract = "camerastatus.bridge.v1";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
    };

    public static string Encode<T>(T value)
    {
        var json = JsonSerializer.Serialize(value, Options);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidDataException("桥接响应超过 64 KiB。");
        return json;
    }

    public static string Format(DateTimeOffset value) => value.ToString("O");
}
