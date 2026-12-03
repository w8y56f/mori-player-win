using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;

namespace MoriPlayer;

public partial class MainWindow : Window
{
    private static readonly float[] Rates = [0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 3f, 4f];
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private LibVLC? engine;
    private MediaPlayer? player;
    private Media? media;
    private string? currentPath;
    private bool updatingProgress;
    private bool seeking;
    private bool fullscreen;
    private Rect previousBounds;
    private WindowState previousState;

    public MainWindow()
    {
        InitializeComponent();
        RateBox.ItemsSource = Rates.Select(rate => $"{rate:0.##}×").ToArray();
        RateBox.SelectedIndex = 3;
        refresh.Tick += (_, _) => RefreshPlayback();
        RefreshPlayback();
        Loaded += (_, _) =>
        {
            var arguments = Environment.GetCommandLineArgs();
            if (arguments.Length > 1)
                OpenFile(arguments[1]);
        };
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "视频和音频|*.mp4;*.mkv;*.mov;*.avi;*.wmv;*.mpg;*.mpeg;*.flv;*.rm;*.rmvb;*.webm;*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus|所有文件|*.*"
        };
        if (dialog.ShowDialog(this) == true)
            OpenFile(dialog.FileName);
    }

    private void OpenFile(string path)
    {
        if (!File.Exists(path))
        {
            MessageBox.Show(this, "无法读取文件。", "Mori Player", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            if (player is null)
            {
                Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                engine ??= new LibVLC("--no-video-title-show", "--no-sub-autodetect-file");
                player = new MediaPlayer(engine);
                player.EnableMouseInput = false;
                player.EnableKeyInput = false;
                Video.MediaPlayer = player;
            }

            player.Stop();
            seeking = false;
            player.Media = null;
            media?.Dispose();
            media = null;
            currentPath = Path.GetFullPath(path);
            media = new Media(engine!, currentPath, FromType.FromPath);
            Title = $"{Path.GetFileName(path)} — Mori Player";
            Welcome.Visibility = Visibility.Collapsed;
            Video.Visibility = Visibility.Visible;
            player.Media = media;
            player.Volume = (int)VolumeSlider.Value;
            if (!player.Play())
                ShowPlaybackError("无法开始播放");
            else
            {
                ApplyRate();
                refresh.Start();
            }
        }
        catch (Exception error)
        {
            ShowPlaybackError(error.Message);
        }
        RefreshPlayback();
    }

    private void ShowPlaybackError(string reason)
    {
        refresh.Stop();
        player?.Stop();
        Video.Visibility = Visibility.Hidden;
        Welcome.Visibility = Visibility.Visible;
        Message.Text = $"{reason}\n{Path.GetFileName(currentPath)}";
    }

    private void RefreshPlayback()
    {
        if (player?.State == VLCState.Error && refresh.IsEnabled)
            ShowPlaybackError("无法播放此文件");

        bool open = media is not null && Welcome.Visibility == Visibility.Collapsed;
        bool canSeek = open && player!.IsSeekable && player.Length > 0;
        PlayButton.IsEnabled = open;
        StopButton.IsEnabled = open;
        PlayButton.Content = player?.IsPlaying == true ? "暂停" : "播放";
        SeekSlider.IsEnabled = BackButton.IsEnabled = ForwardButton.IsEnabled = canSeek;
        long duration = open ? Math.Max(0, player!.Length) : 0;
        long position = open && player!.State is not (VLCState.Stopped or VLCState.Ended)
            ? Math.Max(0, player.Time) : 0;
        updatingProgress = true;
        SeekSlider.Maximum = Math.Max(1, duration);
        if (!seeking)
            SeekSlider.Value = Math.Min(position, SeekSlider.Maximum);
        updatingProgress = false;
        PositionText.Text = FormatTime((long)SeekSlider.Value);
        DurationText.Text = FormatTime(duration);
        VolumeText.Text = $"{VolumeSlider.Value:0}%";
    }

    private static string FormatTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return time.TotalHours >= 1 ? $"{(long)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : time.ToString(@"mm\:ss");
    }

    private void OnPlay(object sender, RoutedEventArgs e) => TogglePlayback();

    private void TogglePlayback()
    {
        if (player is null || media is null || Welcome.Visibility == Visibility.Visible)
            return;
        if (player.IsPlaying)
            player.SetPause(true);
        else if (player.State == VLCState.Paused)
            player.SetPause(false);
        else if (player.State is not (VLCState.Opening or VLCState.Buffering))
        {
            if (player.State == VLCState.Ended)
                player.Stop();
            if (!player.Play())
                ShowPlaybackError("无法开始播放");
            else
                ApplyRate();
        }
        RefreshPlayback();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        player?.Stop();
        seeking = false;
        RefreshPlayback();
    }

    private void OnBack(object sender, RoutedEventArgs e) => Skip(-5000);
    private void OnForward(object sender, RoutedEventArgs e) => Skip(5000);

    private void Skip(long milliseconds)
    {
        if (player is { IsSeekable: true, Length: > 0 })
            player.Time = Math.Clamp(player.Time + milliseconds, 0, player.Length);
        RefreshPlayback();
    }

    private void OnSeekStart(object sender, DragStartedEventArgs e) => seeking = true;

    private void OnSeekEnd(object sender, DragCompletedEventArgs e)
    {
        if (!seeking)
            return;
        seeking = false;
        if (!e.Canceled && player?.IsSeekable == true)
            player.Time = (long)SeekSlider.Value;
    }

    private void OnSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingProgress || PositionText is null)
            return;
        PositionText.Text = FormatTime((long)e.NewValue);
        if (!seeking && player?.IsSeekable == true)
            player.Time = (long)e.NewValue;
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText is not null)
            VolumeText.Text = $"{e.NewValue:0}%";
        if (player is not null)
            player.Volume = (int)e.NewValue;
    }

    private void OnRateChanged(object sender, SelectionChangedEventArgs e) => ApplyRate();

    private void ApplyRate()
    {
        if (RateBox.SelectedIndex >= 0)
            player?.SetRate(Rates[RateBox.SelectedIndex]);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDroppedFile(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (GetDroppedFile(e) is { } path)
            OpenFile(path);
        e.Handled = true;
    }

    private static string? GetDroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] paths ? paths.FirstOrDefault(File.Exists) : null;

    private void OnVideoClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            ToggleFullscreen();
    }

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
        FullscreenButton.Content = fullscreen ? "退出全屏" : "全屏";
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            OnOpen(sender, e);
        else if (e.Key == Key.F11 || (e.Key == Key.Escape && fullscreen))
            ToggleFullscreen();
        else if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is ComboBox or ComboBoxItem or Slider)
            return;
        else
        {
            switch (e.Key)
            {
                case Key.Space when e.OriginalSource is not Button: TogglePlayback(); break;
                case Key.Left: Skip(-5000); break;
                case Key.Right: Skip(5000); break;
                case Key.Up: VolumeSlider.Value += 5; break;
                case Key.Down: VolumeSlider.Value -= 5; break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        refresh.Stop();
        player?.Stop();
        Video.MediaPlayer = null;
        player?.Dispose();
        media?.Dispose();
        engine?.Dispose();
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

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
