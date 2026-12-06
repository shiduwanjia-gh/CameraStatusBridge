using CameraActivityMonitor.Models;

namespace CameraActivityMonitor;

/// <summary>
/// 原插件的静态设置载体。合并包中的入口会替它完成初始化。
/// </summary>
public static class Plugin
{
    public static Settings Settings { get; set; } = new Settings();
}
