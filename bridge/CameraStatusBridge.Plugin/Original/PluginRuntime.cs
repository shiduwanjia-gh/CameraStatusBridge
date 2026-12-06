using CameraActivityMonitor.Controls;
using CameraActivityMonitor.Models;
using CameraActivityMonitor.Services;
using CameraActivityMonitor.ViewModels;
using CameraActivityMonitor.Views;
using ClassIsland.Core;
using ClassIsland.Core.Extensions.Registry;
using ClassIsland.Shared;
using ClassIsland.Shared.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Windows.Win32;

namespace CameraActivityMonitor;

/// <summary>
/// 把原 CameraActivityMonitor 插件的初始化逻辑内联到合并包中，
/// 不再依赖单独安装的原插件。
/// </summary>
public static class PluginRuntime
{
    public static void Initialize(HostBuilderContext context, IServiceCollection services, string configFolder)
    {
        var settingsPath = Path.Combine(configFolder, "Settings.json");
        Plugin.Settings = ConfigureFileHelper.LoadConfig<Settings>(settingsPath);
        Plugin.Settings.PropertyChanged += (_, _) => ConfigureFileHelper.SaveConfig(settingsPath, Plugin.Settings);

        PInvoke.MFStartup(PInvoke.MF_VERSION, 0);
        AppBase.Current.AppStopping += (_, _) => PInvoke.MFShutdown();

        services.AddSingleton<ICameraActivityMonitorService, CameraActivityMonitorService>();
        services.AddSettingsPage<CameraActivityMonitorSettingsPage>();
        services.AddSingleton<SettingsPageViewModel>();
        services.AddRule<CameraRuleSettings, CameraRuleSettingsControl>(
            "cameraactivitymonitor.iscamerainuse", "摄像头是否被使用", "\uE392");

        AppBase.Current.AppStarted += (_, _) =>
        {
            if (Plugin.Settings.AutoStart && Plugin.Settings.SelectedCamera is not null)
            {
                var service = IAppHost.GetService<ICameraActivityMonitorService>();
                service.StartMonitoring(Plugin.Settings.SelectedCamera.Id);
            }
        };
    }
}
