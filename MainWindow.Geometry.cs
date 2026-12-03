using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow
{
    private bool fullscreen;
    private Rect previousBounds;
    private WindowState previousState;
    private bool awaitingVideoSize;
    private bool manuallySized;
    private Size sizingStart;
    private HwndSource? mainSource;

    private void OnFullscreen(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (fullscreen)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            (Left, Top, Width, Height) = (previousBounds.Left, previousBounds.Top, previousBounds.Width, previousBounds.Height);
            WindowState = previousState;
        }
        else
        {
            var handle = new WindowInteropHelper(this).Handle;
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref monitor))
                return;
            previousState = WindowState;
            previousBounds = RestoreBounds;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            var bounds = monitor.Screen;
            SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x0014);
        }
        fullscreen = !fullscreen;
        UpdateFullscreenLabel();
        UpdateControlsHost();
    }

    private void UpdateFullscreenLabel()
    {
        FullscreenIcon.Data = fullscreen ? ExitFullscreenGlyph : EnterFullscreenGlyph;
        SetButtonLabel(FullscreenButton, fullscreen ? Text("退出全屏", "Exit fullscreen") : Text("全屏", "Fullscreen"), "F11");
    }

    private IntPtr OnMainWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int enterSizeMove = 0x0231;
        const int exitSizeMove = 0x0232;
        if (message == enterSizeMove)
            sizingStart = new Size(ActualWidth, ActualHeight);
        if (message == exitSizeMove && !fullscreen && WindowState == WindowState.Normal &&
            (Math.Abs(sizingStart.Width - ActualWidth) > 1 || Math.Abs(sizingStart.Height - ActualHeight) > 1))
        {
            manuallySized = true;
            awaitingVideoSize = false;
            Current.LastWidth = ActualWidth;
            Current.LastHeight = ActualHeight;
            SaveLater();
        }
        return IntPtr.Zero;
    }

    private void TryApplyVideoSize()
    {
        if (fullscreen || WindowState != WindowState.Normal || player?.VoutCount is not > 0)
            return;
        uint width = 0, height = 0;
        player.Size(0, ref width, ref height);
        if (width == 0 || height == 0)
            return;
        awaitingVideoSize = false;
        if (Current.InitialSize == "Remember")
        {
            ApplyWindowSize(Current.LastWidth, Current.LastHeight);
            return;
        }
        if (!TryGetWorkArea(out var work, out var dpi))
            return;
        double extraWidth = Math.Max(0, ActualWidth - Video.ActualWidth);
        double extraHeight = Math.Max(0, ActualHeight - Video.ActualHeight);
        double available = Current.InitialSize == "Original" ? 1 : 0.78;
        double scale = Math.Min((work.Width * available - extraWidth) / width,
            (work.Height * available - extraHeight) / height);
        if (Current.InitialSize == "Original")
            scale = Math.Min(scale, Math.Min(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY));
        ApplyWindowSize(width * scale + extraWidth, height * scale + extraHeight);
    }

    private void ApplyWindowSize(double width, double height)
    {
        if (!TryGetWorkArea(out var work, out var dpi) || !double.IsFinite(width) || !double.IsFinite(height))
            return;
        var window = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(window, out var bounds))
            return;
        width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, work.Width));
        height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, work.Height));
        double left = Math.Clamp(bounds.Left / dpi.DpiScaleX, work.Left, Math.Max(work.Left, work.Right - width));
        double top = Math.Clamp(bounds.Top / dpi.DpiScaleY, work.Top, Math.Max(work.Top, work.Bottom - height));
        SetWindowPos(window, IntPtr.Zero, (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY),
            (int)Math.Round(width * dpi.DpiScaleX), (int)Math.Round(height * dpi.DpiScaleY), 0x0014);
    }

    private bool TryGetWorkArea(out Rect work, out DpiScale dpi)
    {
        dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var window = new WindowInteropHelper(this).Handle;
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref monitor))
        {
            work = Rect.Empty;
            return false;
        }
        var area = monitor.WorkArea;
        work = new Rect(area.Left / dpi.DpiScaleX, area.Top / dpi.DpiScaleY,
            (area.Right - area.Left) / dpi.DpiScaleX, (area.Bottom - area.Top) / dpi.DpiScaleY);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Screen, WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
