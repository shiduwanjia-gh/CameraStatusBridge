using Avalonia;
using Avalonia.Controls;

namespace CameraActivityMonitor.Controls;

public partial class CheckOrDismiss : UserControl
{
    public CheckOrDismiss()
    {
        InitializeComponent();
    }

    public static readonly StyledProperty<bool> StatusProperty =
        AvaloniaProperty.Register<CheckOrDismiss, bool>(nameof(Status), false);

    public bool Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }
}
