### 项目维护中，可能不可用
# CameraStatusBridge

检测摄像头是否被占用，并在屏幕右上角显示红色圆点提示。提供两种方案：

- **方案1 · 独立监控**：直接调用 Windows Media Foundation，不依赖 ClassIsland。
- **方案2 · ClassIsland 桥接**：通过 ClassIsland IPC 读取摄像头状态。`CameraStatusBridge.cipx` 已合并原插件，单独安装即可，无需再装原插件。

## 目录结构

- `standalone/` — 方案1：CLI、GUI、托盘程序
- `bridge/` — 方案2：插件、IPC 契约、Probe、GUI、托盘程序
- `shared/TrayUi.cs` — 两个托盘程序共用的红点、编辑覆盖层、开机自启等代码

## 托盘菜单

- 更改大小/位置：拖动蓝框或红点移动，拖四角手柄缩放，确定/取消
- 红点置顶：普通置顶 / 强力置顶 / 不置顶
- 开机自启：写入当前用户的启动项
- 以管理员身份运行（重启）
- 退出

鼠标移到红点上时红点会自动隐藏，点击可直接穿透到后面的窗口。设置保存在程序同目录的 `settings.json`。

## 构建

需要 .NET 8 SDK 和 Windows SDK。在项目根目录执行：

```bash
dotnet publish standalone/CameraMonitor.Tray/CameraMonitor.Tray.csproj -c Release
dotnet publish bridge/CameraStatusBridge.Tray/CameraStatusBridge.Tray.csproj -c Release
```
