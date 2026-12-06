using System.Text;
using System.Text.Json;
using CameraStatusBridge.Contracts;
using ClassIsland.Shared.IPC;
using dotnetCampus.Ipc.CompilerServices.GeneratedProxies;

if (args.Length > 1 || (args.Length == 1 && args[0] is not ("hello" or "snapshot")))
    return 2;

_ = Task.Run(async () =>
{
    await Task.Delay(8000);
    Environment.Exit(4);
});

var stdout = Console.Out;
Console.SetOut(Console.Error);

var client = new IpcClient();
using var provider = client.Provider;
try
{
    await client.Connect().WaitAsync(TimeSpan.FromSeconds(4));
    var bridge = provider.CreateIpcProxy<ICameraStatusBridge>(client.PeerProxy!);

    var json = args.Length == 1 && args[0] == "hello"
        ? await bridge.GetHelloAsync().WaitAsync(TimeSpan.FromSeconds(3))
        : await bridge.GetSnapshotAsync().WaitAsync(TimeSpan.FromSeconds(3));

    if (Encoding.UTF8.GetByteCount(json) > CameraStatusProtocol.MaxBytes)
        throw new InvalidDataException("桥接响应过大");

    using var document = JsonDocument.Parse(json);
    if (document.RootElement.GetProperty("protocolVersion").GetInt32() != CameraStatusProtocol.Version)
        throw new InvalidDataException("协议版本不匹配");

    stdout.WriteLine(json);
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    var baseError = error.GetBaseException();
    var code = baseError is NotSupportedException
        ? "ClassIslandNotRunningOrServiceMissing"
        : baseError.GetType().Name;
    stdout.WriteLine(JsonSerializer.Serialize(new { error = code }));
    return 3;
}
