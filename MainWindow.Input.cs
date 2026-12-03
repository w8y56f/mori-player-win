using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow
{
    private readonly DispatcherTimer singleClick = new();
    private readonly DispatcherTimer hideControls = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer hidePlaybackHint = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer hideSpeedHint = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer hideSeekHint = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly ToolTip seekHint = new() { Placement = PlacementMode.Top };
    private HwndSource? videoSource;
    private Window? inputWindow;
    private bool activationClick;
    private bool suppressClick;
    private bool draggingVideo;
    private Point pressCursor;
    private Point lastClickCursor;
    private long lastClickTime;
    private NativeRect pressBounds;

    private void OnVideoInputLoaded(object sender, RoutedEventArgs e)
    {
        inputWindow = Window.GetWindow(VideoInput);
        if (inputWindow is not null && inputWindow != this)
            inputWindow.PreviewKeyDown += OnKeyDown;
        videoSource = PresentationSource.FromVisual(VideoInput) as HwndSource;
        videoSource?.AddHook(OnVideoWindowMessage);
    }

    private void OnVideoInputUnloaded(object sender, RoutedEventArgs e)
    {
        if (inputWindow is not null && inputWindow != this)
            inputWindow.PreviewKeyDown -= OnKeyDown;
        inputWindow = null;
        videoSource?.RemoveHook(OnVideoWindowMessage);
        videoSource = null;
    }

    private IntPtr OnVideoWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int mouseActivate = 0x0021;
        const int leftButtonDown = 0x0201;
        if (message == mouseActivate && ((long)lParam >> 16 & 0xFFFF) == leftButtonDown)
        {
            activationClick = !IsActive;
            Dispatcher.InvokeAsync(() => activationClick = false, DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }

    private void OnVideoDown(object sender, MouseButtonEventArgs e)
    {
        if (!GetCursorPos(out var cursor))
            return;
        suppressClick = Current.ActivateOnFirstClick && (activationClick || !IsActive &&
            GetForegroundWindow() != videoSource?.Handle);
        activationClick = false;
        pressCursor = new Point(cursor.X, cursor.Y);
        GetWindowRect(new WindowInteropHelper(this).Handle, out pressBounds);
        draggingVideo = false;
        VideoInput.CaptureMouse();
        e.Handled = true;
    }

    private void OnVideoMove(object sender, MouseEventArgs e)
    {
        if (!VideoInput.IsMouseCaptured || fullscreen || WindowState != WindowState.Normal ||
            !GetCursorPos(out var cursor))
            return;
        var offset = new Point(cursor.X, cursor.Y) - pressCursor;
        if (!draggingVideo && NearClick(offset, SystemParameters.MinimumHorizontalDragDistance,
                SystemParameters.MinimumVerticalDragDistance))
            return;
        draggingVideo = true;
        singleClick.Stop();
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
            pressBounds.Left + (int)offset.X, pressBounds.Top + (int)offset.Y, 0, 0, 0x0015);
    }

    private void OnVideoUp(object sender, MouseButtonEventArgs e)
    {
        if (!VideoInput.IsMouseCaptured)
            return;
        VideoInput.ReleaseMouseCapture();
        if (draggingVideo || suppressClick || !VideoInput.IsMouseOver)
            return;
        if (singleClick.IsEnabled && Stopwatch.GetElapsedTime(lastClickTime).TotalMilliseconds <= Current.DoubleClickMilliseconds
            && NearClick(pressCursor - lastClickCursor, SystemParameters.MinimumHorizontalDragDistance,
                SystemParameters.MinimumVerticalDragDistance))
        {
            singleClick.Stop();
            if (!fullscreen)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else
        {
            if (singleClick.IsEnabled)
                RunSingleClick();
            lastClickTime = Stopwatch.GetTimestamp();
            lastClickCursor = pressCursor;
            singleClick.Interval = TimeSpan.FromMilliseconds(Current.DoubleClickMilliseconds);
            singleClick.Start();
        }
        e.Handled = true;
    }

    private bool NearClick(Vector offset, double x, double y)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        return Math.Abs(offset.X) <= x * dpi.DpiScaleX && Math.Abs(offset.Y) <= y * dpi.DpiScaleY;
    }

    private void RunSingleClick()
    {
        singleClick.Stop();
        TogglePlayback();
    }

    private void OnVideoWheel(object sender, MouseWheelEventArgs e)
    {
        VolumeSlider.Value += Math.Sign(e.Delta) * 5 * (Current.ReverseWheel ? -1 : 1);
        e.Handled = true;
    }

    private void ShowPlaybackHint(string label)
    {
        PlaybackHintText.Text = label;
        PlaybackHint.Visibility = Visibility.Visible;
        Restart(hidePlaybackHint);
    }

    private void ShowSeekHint()
    {
        seekHint.Content = FormatTime((long)SeekSlider.Value);
        seekHint.PlacementTarget = (SeekSlider.Template.FindName("PART_Track", SeekSlider) as Track)?.Thumb ?? (UIElement)SeekSlider;
        seekHint.IsOpen = true;
    }

    private static void Restart(DispatcherTimer timer)
    {
        timer.Stop();
        timer.Start();
    }

    private void UpdateControlsHost()
    {
        bool overlay = fullscreen && Video.Visibility == Visibility.Visible;
        if (overlay && PlayerLayout.Children.Contains(ControlsBar))
        {
            PlayerLayout.Children.Remove(ControlsBar);
            VideoOverlay.Children.Add(ControlsBar);
        }
        else if (!overlay && VideoOverlay.Children.Contains(ControlsBar))
        {
            VideoOverlay.Children.Remove(ControlsBar);
            PlayerLayout.Children.Insert(0, ControlsBar);
        }
        ControlsBar.Visibility = Visibility.Visible;
        hideControls.Stop();
        if (overlay)
            hideControls.Start();
    }

    private void OnPlayerMouseMove(object sender, MouseEventArgs e)
    {
        if (!fullscreen || !VideoOverlay.Children.Contains(ControlsBar))
            return;
        ControlsBar.Visibility = Visibility.Visible;
        Restart(hideControls);
    }

    private void HideFullscreenControls()
    {
        if (ControlsBar.IsMouseOver || ControlsBar.IsMouseCaptureWithin || seeking || RateBox.IsDropDownOpen)
            return;
        hideControls.Stop();
        ControlsBar.Visibility = Visibility.Collapsed;
    }
}
