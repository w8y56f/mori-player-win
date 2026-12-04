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
    private readonly DispatcherTimer hideControls = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer hidePlaybackHint = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer hideSpeedHint = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer hideSeekHint = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly ToolTip seekHint = new() { Placement = PlacementMode.Top, IsHitTestVisible = false };
    private HwndSource? videoSource;
    private Window? inputWindow;
    private bool activationClick;
    private bool suppressClick;
    private bool draggingVideo;
    private Point pressCursor;
    private Point lastClickCursor;
    private long lastClickTime;
    private NativeRect pressBounds;
    private const double InactiveControlOpacity = 0.60;
    private const double DisabledControlOpacity = 0.40;

    internal bool HasPlayerFocus => IsActive || inputWindow?.IsActive == true;

    private void OnPlayerActivationChanged(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(UpdateFocusAppearance, DispatcherPriority.Background);

    private void UpdateFocusAppearance()
    {
        bool active = HasPlayerFocus;
        double opacity = active ? 1 : InactiveControlOpacity;
        ControlsBar.SetResourceReference(BackgroundProperty, active ? "Panel" : "InactivePanel");
        SeekSlider.SetResourceReference(ForegroundProperty, active ? "Accent" : "InactiveSeekProgress");
        SeekSlider.SetResourceReference(BorderBrushProperty, active ? "BorderTone" : "InactiveSeekTrack");
        SeekSlider.SetResourceReference(BackgroundProperty, active ? "Ink" : "InactiveSeekProgress");
        PlaybackButtons.Opacity = SecondaryControls.Opacity = opacity;
        UpdateTimeLabelOpacity();
        TopmostButton.Opacity = active || Topmost ? 1 : InactiveControlOpacity;
        ApplyTitleBar(this);
    }

    private void UpdateTimeLabelOpacity() =>
        PositionText.Opacity = DurationText.Opacity =
            (HasPlayerFocus ? 1 : InactiveControlOpacity) * (RateBox.IsEnabled ? 1 : DisabledControlOpacity);

    private void OnVideoInputLoaded(object sender, RoutedEventArgs e)
    {
        inputWindow = Window.GetWindow(VideoInput);
        if (inputWindow is not null && inputWindow != this)
        {
            inputWindow.PreviewKeyDown += OnKeyDown;
            inputWindow.Activated += OnPlayerActivationChanged;
            inputWindow.Deactivated += OnPlayerActivationChanged;
        }
        videoSource = PresentationSource.FromVisual(VideoInput) as HwndSource;
        videoSource?.AddHook(OnVideoWindowMessage);
    }

    private void OnVideoInputUnloaded(object sender, RoutedEventArgs e)
    {
        if (inputWindow is not null && inputWindow != this)
        {
            inputWindow.PreviewKeyDown -= OnKeyDown;
            inputWindow.Activated -= OnPlayerActivationChanged;
            inputWindow.Deactivated -= OnPlayerActivationChanged;
        }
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
            activationClick = !HasPlayerFocus;
            Dispatcher.InvokeAsync(() => activationClick = false, DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }

    private void OnVideoDown(object sender, MouseButtonEventArgs e)
    {
        if (!GetCursorPos(out var cursor))
            return;
        suppressClick = Current.ActivateOnFirstClick && (activationClick || !HasPlayerFocus);
        activationClick = false;
        // The video overlay has its own HWND. Activate its owner so the player title bar regains focus too.
        if (!IsActive)
            Activate();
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
            ToggleFullscreen();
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

    private void ShowPlaybackHint(string label, System.Windows.Media.Geometry? icon = null, string? detail = null)
    {
        PlaybackHintDetail.Text = detail;
        PlaybackHintDetail.Visibility = detail is null ? Visibility.Collapsed : Visibility.Visible;
        PlaybackHintIcon.Data = icon;
        PlaybackHintIcon.Fill = ReferenceEquals(icon, SubtitleGlyph) ? null : System.Windows.Media.Brushes.White;
        PlaybackHintIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        PlaybackHintText.Text = label;
        PlaybackHint.Visibility = Visibility.Visible;
        Restart(hidePlaybackHint);
    }

    private Track? SeekTrack => SeekSlider.Template.FindName("PART_Track", SeekSlider) as Track;

    private void OnSeekHover(object sender, MouseEventArgs e)
    {
        if (!SeekSlider.IsEnabled || seeking || hideSeekHint.IsEnabled || SeekTrack is not { } track)
            return;
        var point = e.GetPosition(track);
        var target = track.ValueFromPoint(point);
        if (!double.IsFinite(target))
            return;
        seekHint.Content = FormatTime((long)Math.Clamp(target, SeekSlider.Minimum, SeekSlider.Maximum));
        seekHint.PlacementTarget = SeekSlider;
        seekHint.PlacementRectangle = new Rect(e.GetPosition(SeekSlider).X, 0, 1, SeekSlider.ActualHeight);
        seekHint.IsOpen = true;
    }

    private void OnSeekLeave(object sender, MouseEventArgs e)
    {
        if (!seeking && !hideSeekHint.IsEnabled)
            seekHint.IsOpen = false;
    }

    private void ShowSeekResult()
    {
        string status = player?.IsPlaying == true ? Text("播放中", "Playing") : Text("已暂停", "Paused");
        seekHint.Content = $"{FormatTime((long)SeekSlider.Value)} · {status}";
        seekHint.PlacementTarget = SeekTrack?.Thumb ?? (UIElement)SeekSlider;
        seekHint.PlacementRectangle = Rect.Empty;
        seekHint.IsOpen = true;
        if (!seeking)
            Restart(hideSeekHint);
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
        UpdateHistoryLayout();
        hideControls.Stop();
        if (overlay && HistoryPanel.Visibility != Visibility.Visible)
            hideControls.Start();
    }

    private void OnPlayerMouseMove(object sender, MouseEventArgs e)
    {
        if (!fullscreen || !VideoOverlay.Children.Contains(ControlsBar))
            return;
        ControlsBar.Visibility = Visibility.Visible;
        if (HistoryPanel.Visibility != Visibility.Visible)
            Restart(hideControls);
    }

    private void HideFullscreenControls()
    {
        if (ControlsBar.IsMouseOver || ControlsBar.IsMouseCaptureWithin || seeking || RateBox.IsDropDownOpen ||
            SubtitleButton.ContextMenu?.IsOpen == true ||
            HistoryPanel.Visibility == Visibility.Visible)
            return;
        hideControls.Stop();
        ControlsBar.Visibility = Visibility.Collapsed;
    }
}
