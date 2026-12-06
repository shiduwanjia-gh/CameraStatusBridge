using CommunityToolkit.Mvvm.ComponentModel;

namespace CameraActivityMonitor.Models;

public partial class CameraRuleSettings : ObservableObject
{
    [ObservableProperty]
    private bool _matchProcessName;

    [ObservableProperty]
    private string? _processName;
}
