using CameraActivityMonitor.ViewModels;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;

namespace CameraActivityMonitor.Views;

[SettingsPageInfo(
    "CameraActivityMonitorSettingsPage",
    "CameraActivityMonitor",
    "\uE392",
    "\uE391",
    SettingsPageCategory.External
)]
public partial class CameraActivityMonitorSettingsPage : SettingsPageBase
{
    private readonly SettingsPageViewModel _viewModel;

    public CameraActivityMonitorSettingsPage(SettingsPageViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
    }
}
