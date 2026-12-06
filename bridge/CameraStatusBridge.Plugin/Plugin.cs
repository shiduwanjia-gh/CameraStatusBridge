using ClassIsland.Core;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CameraStatusBridge.Plugin;

[PluginEntrance]
public sealed class Plugin : PluginBase
{
    private CameraStatusBridgeService? _bridge;

    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        CameraActivityMonitor.PluginRuntime.Initialize(context, services, PluginConfigFolder);
        services.AddSingleton<CameraStatusBridgeService>();
        AppBase.Current.AppStarted += Started;
        AppBase.Current.AppStopping += Stopping;
    }

    private void Started(object? sender, EventArgs args)
    {
        try
        {
            _bridge = IAppHost.GetService<CameraStatusBridgeService>();
            _bridge.Start();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"CameraStatusBridge 启动失败：{error.GetBaseException().GetType().Name}");
        }
    }

    private void Stopping(object? sender, EventArgs args)
    {
        AppBase.Current.AppStarted -= Started;
        AppBase.Current.AppStopping -= Stopping;
        _bridge?.Dispose();
    }
}
