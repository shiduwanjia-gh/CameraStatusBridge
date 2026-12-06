using System.Diagnostics;
using System.Drawing;
using Microsoft.Win32;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Forms;

namespace CameraStatusBridge.TrayUi;

public enum DotSizePreset
{
    Small,
    Medium,
    Large,
    Custom
}

public enum DotTopMostMode
{
    Off,
    Normal,
    Strong
}

public sealed class TrayDotSettings
{
    public DotSizePreset Preset { get; set; } = DotSizePreset.Small;
    public int CustomSize { get; set; } = 14;
    public DotTopMostMode TopMost { get; set; } = DotTopMostMode.Normal;
    public int DotX { get; set; } = -1;
    public int DotY { get; set; } = -1;

    public int EffectiveSize => Preset switch
    {
        DotSizePreset.Small => 14,
        DotSizePreset.Medium => 20,
        DotSizePreset.Large => 28,
        _ => Math.Clamp(CustomSize, 6, 80)
    };
}

public static class TraySettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static TrayDotSettings Load(string appName)
    {
        try
        {
            var path = GetPath(appName);
            if (!File.Exists(path))
            {
                // 从旧版 %AppData% 位置迁移一次，保留用户已有的设置。
                var legacy = GetLegacyPath(appName);
                if (File.Exists(legacy))
                {
                    var migrated = JsonSerializer.Deserialize<TrayDotSettings>(File.ReadAllText(legacy), Options)
                                   ?? new TrayDotSettings();
                    Save(appName, migrated);
                    return migrated;
                }

                return new TrayDotSettings();
            }

            return JsonSerializer.Deserialize<TrayDotSettings>(File.ReadAllText(path), Options) ?? new TrayDotSettings();
        }
        catch
        {
            return new TrayDotSettings();
        }
    }

    public static void Save(string appName, TrayDotSettings settings)
    {
        try
        {
            var path = GetPath(appName);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
        }
        catch
        {
            // 设置保存失败不应影响托盘程序主功能。
        }
    }

    private static string GetPath(string appName)
    {
        // 设置文件与可执行文件放在同一目录，而不是 %AppData%。
        return Path.Combine(AppContext.BaseDirectory, "settings.json");
    }

    private static string GetLegacyPath(string appName)
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            appName,
            "settings.json");
    }
}

/// <summary>
/// 屏幕右上角的红色圆点窗口。无边框、不显示在任务栏。
/// 鼠标移到圆点上时自动隐藏窗口，让点击落到后面的程序上（真正的“穿透”）。
/// </summary>
public sealed class RedDotWindow : Form
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    private readonly System.Windows.Forms.Timer _topMostTimer = new() { Interval = 100 };
    private readonly System.Windows.Forms.Timer _hoverTimer = new() { Interval = 40 };
    private DotTopMostMode _topMostMode = DotTopMostMode.Normal;
    private bool _editMode;
    private bool _statusVisible;
    private bool _hoverHiding;
    private bool _hasCustomPosition;

    public RedDotWindow(int size = 14, DotTopMostMode topMost = DotTopMostMode.Normal, int x = -1, int y = -1)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = topMost != DotTopMostMode.Off;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Red;
        Visible = false;

        _topMostTimer.Tick += (_, _) => ApplyStrongTopMost();
        _hoverTimer.Tick += (_, _) => CheckHover();
        SetSize(size);
        _ = Handle;
        if (x >= 0 && y >= 0)
            SetPosition(x, y);
        SetTopMostMode(topMost);
        _hoverTimer.Start();
    }

    public int CurrentSize { get; private set; }

    public bool EditMode => _editMode;

    public event Action? PositionChanged;

    public void SetSize(int size, bool preserveLocation = false)
    {
        CurrentSize = Math.Clamp(size, 6, 80);
        Size = new Size(CurrentSize, CurrentSize);
        Location = preserveLocation || _hasCustomPosition ? Clamp(Location) : DefaultLocation();

        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, CurrentSize, CurrentSize);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
        Invalidate();
    }

    public void SetPosition(int x, int y)
    {
        _hasCustomPosition = true;
        Location = Clamp(new Point(x, y));
        PositionChanged?.Invoke();
    }

    public Point GetPosition() => Location;

    public void SetStatusVisible(bool visible)
    {
        _statusVisible = visible;
        UpdateVisibility();
    }

    /// <summary>
    /// 编辑模式：隐藏真实红点，由覆盖层绘制替代红点并负责全部交互。
    /// </summary>
    public void BeginEdit()
    {
        if (_editMode)
            return;

        _editMode = true;
        _hoverHiding = false;
        UpdateVisibility();
    }

    public void EndEdit()
    {
        if (!_editMode)
            return;

        _editMode = false;
        UpdateVisibility();
        CheckHover();
    }

    /// <summary>
    /// 统一决定窗口是否显示：摄像头占用 且 非编辑 且 鼠标不在圆点上。
    /// </summary>
    private void UpdateVisibility()
    {
        if (!IsDisposed)
            Visible = _statusVisible && !_editMode && !_hoverHiding;
    }

    /// <summary>
    /// WS_EX_TRANSPARENT 在部分系统/置顶场景下并不可靠。
    /// 直接检测鼠标是否落在圆点矩形内：进入即隐藏窗口，点击自然穿透；
    /// 离开即恢复，保证红点仍然可见。
    /// </summary>
    private void CheckHover()
    {
        if (_editMode || IsDisposed)
        {
            if (_hoverHiding)
            {
                _hoverHiding = false;
                UpdateVisibility();
            }
            return;
        }

        var mouse = MousePosition;
        var cx = Left + Width / 2.0;
        var cy = Top + Height / 2.0;
        var rx = Width / 2.0;
        var ry = Height / 2.0;
        var dx = (mouse.X - cx) / rx;
        var dy = (mouse.Y - cy) / ry;
        var inside = dx * dx + dy * dy <= 1.0;
        if (inside == _hoverHiding)
            return;

        _hoverHiding = inside;
        UpdateVisibility();
    }

    /// <summary>
    /// 强力置顶会每 100ms 重新把窗口压到最上层。
    /// 如果对方窗口以管理员权限运行，本程序也需要以管理员权限运行才有效。
    /// </summary>
    public void SetTopMostMode(DotTopMostMode mode)
    {
        _topMostMode = mode;
        TopMost = mode != DotTopMostMode.Off;

        if (mode == DotTopMostMode.Strong)
        {
            ApplyStrongTopMost();
            _topMostTimer.Start();
        }
        else
        {
            _topMostTimer.Stop();
        }
    }

    private void ApplyStrongTopMost()
    {
        if (_topMostMode != DotTopMostMode.Strong || IsDisposed || !IsHandleCreated || !Visible)
            return;

        SetWindowPos(
            Handle,
            HWND_TOPMOST,
            0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    private Point DefaultLocation()
    {
        var screen = SystemInformation.VirtualScreen;
        return new Point(screen.Right - CurrentSize - 4, screen.Top + 4);
    }

    private Point Clamp(Point point)
    {
        var screen = SystemInformation.VirtualScreen;
        return new Point(
            Math.Clamp(point.X, screen.Left, screen.Right - Width),
            Math.Clamp(point.Y, screen.Top, screen.Bottom - Height));
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x00000080;
            const int WS_EX_NOACTIVATE = 0x08000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return parameters;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
            ApplyStrongTopMost();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _topMostTimer.Stop();
            _topMostTimer.Dispose();
            _hoverTimer.Stop();
            _hoverTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 编辑覆盖层：透明窗口，画蓝色方框和四角手柄，处理拖动。
/// </summary>
internal sealed class DotEditOverlay : Form
{
    private const int FrameMargin = 10;      // 方框与红点之间的间距
    private const int HandleDiameter = 10;   // 四角蓝色小圆点直径
    private const int Pad = 7;
    private const int PenWidth = 2;
    private const int ButtonAreaHeight = 40;
    private const int MinWindowWidth = 116;

    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const byte AC_SRC_OVER = 0;
    private const byte AC_SRC_ALPHA = 1;
    private const uint ULW_ALPHA = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
        public NativePoint(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int CX;
        public int CY;
        public NativeSize(int cx, int cy) { CX = cx; CY = cy; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hWnd, IntPtr hdcDst, ref NativePoint pptDst, ref NativeSize psize,
        IntPtr hdcSrc, ref NativePoint pptSrc, uint crKey, ref BlendFunction pblend, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private enum DragKind
    {
        None,
        Move,
        Resize
    }

    private readonly RedDotWindow _dot;
    private Bitmap? _bitmap;
    private DragKind _drag;
    private int _handle = -1;
    private NativePoint _anchor;
    private Point _dragOffset;
    private bool _syncing;
    private bool _hoverOk;
    private bool _hoverCancel;

    /// <summary>参数为是否提交（确定/取消）。</summary>
    public event Action<bool>? Completed;

    public DotEditOverlay(RedDotWindow dot)
    {
        _dot = dot;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Sync();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
            return parameters;
        }
    }

    protected override bool ShowWithoutActivation => true;

    private int FrameWidth => _dot.CurrentSize + FrameMargin * 2;

    private Rectangle ClientFrame
    {
        get
        {
            var offsetX = (Width - FrameWidth) / 2;
            return new Rectangle(offsetX, Pad, FrameWidth, Height - Pad * 2 - ButtonAreaHeight);
        }
    }

    private Rectangle OkRect => new(Width / 2 - 52, ClientFrame.Bottom + Pad + 6, 48, 24);

    private Rectangle CancelRect => new(Width / 2 + 4, ClientFrame.Bottom + Pad + 6, 48, 24);

    private Point HandleCenter(int index)
    {
        var frame = ClientFrame;
        return index switch
        {
            0 => new Point(frame.Left, frame.Top),
            1 => new Point(frame.Right, frame.Top),
            2 => new Point(frame.Left, frame.Bottom),
            _ => new Point(frame.Right, frame.Bottom)
        };
    }

    private int HitHandle(Point client)
    {
        for (var i = 0; i < 4; i++)
        {
            var center = HandleCenter(i);
            if (Math.Abs(client.X - center.X) <= HandleDiameter / 2 + 3 &&
                Math.Abs(client.Y - center.Y) <= HandleDiameter / 2 + 3)
                return i;
        }
        return -1;
    }

    public void Sync()
    {
        if (_syncing || IsDisposed)
            return;

        _syncing = true;
        try
        {
            var frameWidth = FrameWidth;
            var windowWidth = Math.Max(frameWidth + Pad * 2, MinWindowWidth);
            var windowHeight = frameWidth + Pad * 2 + ButtonAreaHeight;
            var offsetX = (windowWidth - frameWidth) / 2;

            // 红点默认贴屏幕右上角，编辑窗口较宽，必须把窗口完整夹在屏幕内，
            // 否则蓝框/按钮会跑到屏幕外导致点不到。
            var screen = SystemInformation.VirtualScreen;
            var desiredX = _dot.Left - FrameMargin - offsetX;
            var desiredY = _dot.Top - FrameMargin - Pad;
            var x = Math.Clamp(desiredX, screen.Left, Math.Max(screen.Left, screen.Right - windowWidth));
            var y = Math.Clamp(desiredY, screen.Top, Math.Max(screen.Top, screen.Bottom - windowHeight));

            if (x != desiredX || y != desiredY)
            {
                // 窗口被夹回屏幕内，红点要跟着窗口走，保持框住红点。
                var dotX = x + FrameMargin + offsetX;
                var dotY = y + FrameMargin + Pad;
                _dot.SetPosition(dotX, dotY);
            }

            SetBounds(x, y, windowWidth, windowHeight);
            Render();
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// 整个矩形用 alpha=1（不可见但可被 Windows 命中），蓝框、手柄、按钮不透明。
    /// </summary>
    private void Render()
    {
        if (Width <= 0 || Height <= 0)
            return;

        _bitmap?.Dispose();
        _bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);

        using (var graphics = Graphics.FromImage(_bitmap))
        {
            graphics.Clear(Color.FromArgb(1, 0, 0, 0));
            graphics.SmoothingMode = SmoothingMode.None;

            // 编辑期间隐藏真实红点窗口，这里画一个同尺寸同位置的替代红点。
            // 红点与空白区域属于同一个覆盖层窗口，按下红点也能正常拖动。
            var frame = ClientFrame;
            var dotSize = _dot.CurrentSize;
            var dotRect = new Rectangle(
                frame.Left + (frame.Width - dotSize) / 2,
                frame.Top + (frame.Height - dotSize) / 2,
                dotSize,
                dotSize);
            using var redBrush = new SolidBrush(Color.Red);
            graphics.FillEllipse(redBrush, dotRect);

            using var bluePen = new Pen(Color.RoyalBlue, PenWidth);
            graphics.DrawRectangle(bluePen, ClientFrame);

            using var blueBrush = new SolidBrush(Color.RoyalBlue);
            for (var i = 0; i < 4; i++)
            {
                var center = HandleCenter(i);
                graphics.FillEllipse(
                    blueBrush,
                    center.X - HandleDiameter / 2f,
                    center.Y - HandleDiameter / 2f,
                    HandleDiameter,
                    HandleDiameter);
            }

            DrawButton(graphics, OkRect, "确定", _hoverOk);
            DrawButton(graphics, CancelRect, "取消", _hoverCancel);
        }

        var bitmapHandle = _bitmap.GetHbitmap(Color.FromArgb(0));
        var screenDc = GetDC(IntPtr.Zero);
        var memoryDc = CreateCompatibleDC(screenDc);
        var oldBitmap = SelectObject(memoryDc, bitmapHandle);
        try
        {
            var destination = new NativePoint(Left, Top);
            var size = new NativeSize(Width, Height);
            var source = new NativePoint(0, 0);
            var blend = new BlendFunction
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };
            UpdateLayeredWindow(
                Handle, screenDc, ref destination, ref size,
                memoryDc, ref source, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memoryDc, oldBitmap);
            DeleteObject(bitmapHandle);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void DrawButton(Graphics graphics, Rectangle rect, string text, bool hover)
    {
        using var background = new SolidBrush(hover ? Color.RoyalBlue : SystemColors.Control);
        graphics.FillRectangle(background, rect);
        using var border = new Pen(Color.DimGray, 1);
        graphics.DrawRectangle(border, rect);

        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        using var font = new Font("Microsoft YaHei", 9f);
        using var textBrush = new SolidBrush(hover ? Color.White : Color.Black);
        graphics.DrawString(text, font, textBrush, rect, format);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;

        if (OkRect.Contains(e.Location))
        {
            Completed?.Invoke(true);
            return;
        }
        if (CancelRect.Contains(e.Location))
        {
            Completed?.Invoke(false);
            return;
        }

        var handle = HitHandle(e.Location);
        if (handle >= 0)
        {
            _drag = DragKind.Resize;
            _handle = handle;
            var opposite = handle switch { 0 => 3, 1 => 2, 2 => 1, _ => 0 };
            var screenCenter = PointToScreen(HandleCenter(opposite));
            _anchor = new NativePoint(screenCenter.X, screenCenter.Y);
        }
        else
        {
            // 方框内任意位置都按移动处理。
            _drag = DragKind.Move;
            _dragOffset = new Point(MousePosition.X - _dot.Left, MousePosition.Y - _dot.Top);
        }

        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        var ok = OkRect.Contains(e.Location);
        var cancel = CancelRect.Contains(e.Location);
        if (ok != _hoverOk || cancel != _hoverCancel)
        {
            _hoverOk = ok;
            _hoverCancel = cancel;
            Render();
        }

        if (_drag == DragKind.None)
            return;

        var screen = SystemInformation.VirtualScreen;

        if (_drag == DragKind.Move)
        {
            var size = _dot.CurrentSize;
            var x = Math.Clamp(
                MousePosition.X - _dragOffset.X,
                screen.Left + Pad + FrameMargin,
                screen.Right - size - Pad - FrameMargin);
            var y = Math.Clamp(
                MousePosition.Y - _dragOffset.Y,
                screen.Top + Pad + FrameMargin,
                screen.Bottom - size - Pad - FrameMargin);
            _dot.SetPosition(x, y);
        }
        else
        {
            var right = _handle is 1 or 3;
            var bottom = _handle is 2 or 3;
            var side = Math.Max(
                Math.Abs(MousePosition.X - _anchor.X),
                Math.Abs(MousePosition.Y - _anchor.Y));
            var size = Math.Clamp(side - FrameMargin * 2, 6, 80);

            var x = right ? _anchor.X + FrameMargin : _anchor.X - FrameMargin - size;
            var y = bottom ? _anchor.Y + FrameMargin : _anchor.Y - FrameMargin - size;
            x = Math.Clamp(x, screen.Left + Pad, screen.Right - size - Pad);
            y = Math.Clamp(y, screen.Top + Pad, screen.Bottom - size - Pad);

            _dot.SetSize(size, true);
            _dot.SetPosition(x, y);
        }

        Sync();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == DragKind.None)
            return;

        _drag = DragKind.None;
        _handle = -1;
        Capture = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
            Completed?.Invoke(false);
        else if (e.KeyCode == Keys.Enter)
            Completed?.Invoke(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
        base.Dispose(disposing);
    }
}

public static class RedDotMover
{
    public static ToolStripMenuItem CreateMenuItem(RedDotWindow dot, TrayDotSettings settings, Action save)
    {
        return new ToolStripMenuItem("更改大小/位置", null, (_, _) => Begin(dot, settings, save));
    }

    private static void Begin(RedDotWindow dot, TrayDotSettings settings, Action save)
    {
        var originalSize = dot.CurrentSize;
        var original = dot.GetPosition();

        var screen = SystemInformation.VirtualScreen;
        const int margin = 14;
        var start = new Point(
            Math.Clamp(original.X, screen.Left + margin, screen.Right - originalSize - margin),
            Math.Clamp(original.Y, screen.Top + margin, screen.Bottom - originalSize - margin));
        if (start != original)
            dot.SetPosition(start.X, start.Y);

        dot.BeginEdit();

        var overlay = new DotEditOverlay(dot);

        void Finish(bool commit)
        {
            overlay.Completed -= Finish;
            if (commit)
            {
                var position = dot.GetPosition();
                settings.Preset = DotSizePreset.Custom;
                settings.CustomSize = dot.CurrentSize;
                settings.DotX = position.X;
                settings.DotY = position.Y;
                save();
            }
            else
            {
                dot.SetSize(originalSize, true);
                dot.SetPosition(original.X, original.Y);
            }

            overlay.Close();
            overlay.Dispose();
            dot.EndEdit();
        }

        overlay.Completed += Finish;
        overlay.FormClosed += (_, _) =>
        {
            overlay.Completed -= Finish;
            if (dot.EditMode)
                dot.EndEdit();
        };

        overlay.Show();
    }
}

public static class DotTopMostMenu
{
    public static ToolStripMenuItem Build(TrayDotSettings settings, Action changed)
    {
        var parent = new ToolStripMenuItem("红点置顶");

        foreach (var mode in new[] { DotTopMostMode.Normal, DotTopMostMode.Strong, DotTopMostMode.Off })
        {
            var current = mode;
            var item = new ToolStripMenuItem(GetText(current))
            {
                Checked = settings.TopMost == current
            };
            item.Click += (_, _) =>
            {
                settings.TopMost = current;
                changed();
            };
            parent.DropDownItems.Add(item);
        }

        return parent;
    }

    private static string GetText(DotTopMostMode mode)
    {
        return mode switch
        {
            DotTopMostMode.Normal => "普通置顶（默认）",
            DotTopMostMode.Strong => "强力置顶",
            _ => "不置顶"
        };
    }
}

/// <summary>
/// 开机自启：通过当前用户的 Run 注册表项，在登录 Windows 时启动当前 exe。
/// </summary>
public static class TrayAutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled(string appName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(appName) is string;
        }
        catch
        {
            return false;
        }
    }

    public static void SetEnabled(string appName, bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true)
                        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath)
                        ?? throw new InvalidOperationException("无法打开开机启动项注册表。");

        if (enabled)
        {
            // 记录当前正在运行的 exe 路径，带引号以兼容含空格的目录。
            key.SetValue(appName, $"\"{Application.ExecutablePath}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(appName, false);
        }
    }

    public static ToolStripMenuItem BuildMenu(string appName)
    {
        var item = new ToolStripMenuItem("开机自启")
        {
            Checked = IsEnabled(appName)
        };

        item.Click += (_, _) =>
        {
            try
            {
                SetEnabled(appName, !item.Checked);
                item.Checked = IsEnabled(appName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"设置开机自启失败：{ex.Message}",
                    "摄像头状态监控",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        };

        return item;
    }
}

public static class TrayElevation
{
    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ToolStripMenuItem BuildMenu()
    {
        if (IsElevated())
            return new ToolStripMenuItem("已以管理员身份运行") { Enabled = false };

        return new ToolStripMenuItem("以管理员身份运行（重启）", null, (_, _) => RestartElevated());
    }

    private static void RestartElevated()
    {
        try
        {
            var info = new ProcessStartInfo(Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(info);
            Environment.Exit(0);
        }
        catch
        {
            // 用户取消 UAC 时保持原进程继续运行。
        }
    }
}

public static class TrayIconFactory
{
    public static Icon Create()
    {
        using var bitmap = new Bitmap(16, 16);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.FillEllipse(Brushes.Red, 2, 2, 12, 12);
        return Icon.FromHandle(bitmap.GetHicon());
    }
}
