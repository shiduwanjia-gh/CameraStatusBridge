using System.Text.Json;
using System.Text.Json.Serialization;
using CameraMonitor.Cli;
using Windows.Devices.Enumeration;
using Windows.Win32;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private static readonly object StateFileLock = new();

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return 0;
        }

        CameraActivityWatcher.Initialize();
        try
        {
            return args[0] switch
            {
                "list" => await ListCamerasAsync(),
                "watch" => await WatchAsync(args),
                "snapshot" => await SnapshotAsync(args),
                _ => UnknownCommand(args[0])
            };
        }
        finally
        {
            CameraActivityWatcher.Shutdown();
        }
    }

    private static async Task<int> ListCamerasAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        var rows = devices.Select((device, index) => new
        {
            index,
            id = device.Id,
            name = device.Name,
            isEnabled = device.IsEnabled
        });
        Console.WriteLine(JsonSerializer.Serialize(rows, JsonOptions));
        return 0;
    }

    private static async Task<int> WatchAsync(string[] args)
    {
        if (args.Length < 2)
            return Fail("watch 需要摄像头 Id、序号或名称");

        var device = await ResolveDeviceAsync(args[1]);
        if (device is null)
            return Fail($"找不到摄像头：{args[1]}");

        var stateFile = GetOption(args, "--state-file");
        using var watcher = new CameraActivityWatcher(device.Id);
        watcher.ActivityChanged += activity =>
        {
            Console.WriteLine(JsonSerializer.Serialize(activity, JsonOptions));
            if (!string.IsNullOrWhiteSpace(stateFile))
                WriteStateFile(stateFile, activity);
        };

        watcher.Start();
        if (!string.IsNullOrWhiteSpace(stateFile))
            WriteStateFile(stateFile, watcher.Current);

        await Console.Error.WriteLineAsync($"正在监控：{device.Name} ({device.Id})，按 Ctrl+C 退出。");
        using var exit = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            exit.Set();
        };
        exit.Wait();
        return 0;
    }

    private static async Task<int> SnapshotAsync(string[] args)
    {
        if (args.Length < 2)
            return Fail("snapshot 需要摄像头 Id、序号或名称");

        var device = await ResolveDeviceAsync(args[1]);
        if (device is null)
            return Fail($"找不到摄像头：{args[1]}");

        int waitMs = 1500;
        var waitOption = GetOption(args, "--wait-ms");
        if (!string.IsNullOrWhiteSpace(waitOption) && int.TryParse(waitOption, out var parsed) && parsed >= 0)
            waitMs = parsed;

        using var watcher = new CameraActivityWatcher(device.Id);
        watcher.Start();
        await Task.Delay(waitMs);
        Console.WriteLine(JsonSerializer.Serialize(watcher.Current, JsonOptions));
        return 0;
    }

    private static async Task<DeviceInformation?> ResolveDeviceAsync(string selector)
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        if (int.TryParse(selector, out int index))
            return index >= 0 && index < devices.Count ? devices[index] : null;

        return devices.FirstOrDefault(device =>
            string.Equals(device.Id, selector, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(device.Name, selector, StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static void WriteStateFile(string path, CameraActivity activity)
    {
        lock (StateFileLock)
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporary = fullPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(activity, JsonOptions));
            File.Move(temporary, fullPath, true);
        }
    }

    private static int UnknownCommand(string command) => Fail($"未知命令：{command}");

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("""
            用法：
              CameraMonitor.Cli list
              CameraMonitor.Cli watch <摄像头Id|序号|名称> [--state-file <路径>]
              CameraMonitor.Cli snapshot <摄像头Id|序号|名称> [--wait-ms 1500]

            示例：
              CameraMonitor.Cli list
              CameraMonitor.Cli watch 0 --state-file camera-state.json
              CameraMonitor.Cli snapshot "Integrated Camera"
            """);
    }
}
