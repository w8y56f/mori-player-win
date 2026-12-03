using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow : Window
{
    private static readonly float[] Rates = Enumerable.Range(1, 16).Select(step => step / 4f).ToArray();
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private LibVLC? engine;
    private MediaPlayer? player;
    private Media? media;
    private string? currentPath;
    private bool updatingProgress;
    private bool seeking;
    private PlaybackPosition? mediaIdentity;
    private long pendingResume;
    private DateTime nextPositionSave;
    private bool loaded;
    private bool playbackError;
    public MainWindow(string? startupPath)
    {
        InitializeComponent();
        ContextMenu = MakeContextMenu();
        VideoInput.ContextMenu = MakeContextMenu();
        ControlsBar.ContextMenu = MakeContextMenu();
        VolumeSlider.Value = Current.FixedVolume ? Current.InitialVolume : Current.LastVolume;
        Changed += ApplySettings;
        ApplySettings();
        RateBox.ItemsSource = Rates.Select(rate => $"{rate:0.##}×").ToArray();
        RateBox.SelectedIndex = 3;
        singleClick.Tick += (_, _) => RunSingleClick();
        hideControls.Tick += (_, _) => HideFullscreenControls();
        hidePlaybackHint.Tick += (_, _) => { hidePlaybackHint.Stop(); PlaybackHint.Visibility = Visibility.Collapsed; };
        hideSpeedHint.Tick += (_, _) => { hideSpeedHint.Stop(); SpeedHint.Visibility = Visibility.Collapsed; };
        hideSeekHint.Tick += (_, _) => { hideSeekHint.Stop(); seekHint.IsOpen = false; };
        ControlsBar.VerticalAlignment = VerticalAlignment.Bottom;
        ControlsBar.MouseLeave += (_, _) => { if (fullscreen) Restart(hideControls); };
        ControlsBar.IsKeyboardFocusWithinChanged += (_, _) => { if (fullscreen) Restart(hideControls); };
        refresh.Tick += (_, _) => RefreshPlayback();
        RefreshPlayback();
        Loaded += (_, _) =>
        {
            loaded = true;
            if (Current.InitialSize == "Remember")
                ApplyWindowSize(Current.LastWidth, Current.LastHeight);
            if (startupPath is not null)
                OpenFile(startupPath);
        };
        SourceInitialized += (_, _) =>
        {
            mainSource = PresentationSource.FromVisual(this) as HwndSource;
            mainSource?.AddHook(OnMainWindowMessage);
        };
    }

    private ContextMenu MakeContextMenu()
    {
        var menu = new ContextMenu();
        var settings = new MenuItem();
        var topmost = new MenuItem { IsCheckable = true };
        var newWindow = new MenuItem { InputGestureText = "Ctrl+N" };
        settings.Click += (_, _) => ((App)Application.Current).OpenSettings();
        topmost.Click += (_, _) => Topmost = topmost.IsChecked;
        newWindow.Click += (_, _) => ((App)Application.Current).OpenPlayer();
        menu.Items.Add(settings);
        menu.Items.Add(topmost);
        menu.Items.Add(newWindow);
        menu.Opened += (_, _) =>
        {
            settings.Header = Text("设置", "Settings");
            topmost.Header = Text("窗口置顶", "Always on top");
            topmost.IsChecked = Topmost;
            newWindow.Header = Text("新建播放窗口", "New player window");
            newWindow.Visibility = Current.MultipleWindows ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    private void ApplySettings()
    {
        OpenButton.Content = Text("打开", "Open");
        WelcomeOpen.Content = Text("打开文件", "Open file");
        StopButton.Content = Text("停止", "Stop");
        BackButton.Content = Text($"−{Current.SkipSeconds} 秒", $"−{Current.SkipSeconds} s");
        ForwardButton.Content = Text($"+{Current.SkipSeconds} 秒", $"+{Current.SkipSeconds} s");
        PlayButton.ToolTip = Text("空格", "Space");
        System.Windows.Automation.AutomationProperties.SetName(SeekSlider, Text("播放进度", "Playback position"));
        System.Windows.Automation.AutomationProperties.SetName(VolumeSlider, Text("音量", "Volume"));
        System.Windows.Automation.AutomationProperties.SetName(RateBox, Text("播放速度", "Playback speed"));
        if (!playbackError)
            Message.Text = Text("打开或拖入本地视频、音频", "Open or drop a local video or audio file");
        UpdateFullscreenLabel();
        ((App)Application.Current).RefreshShortcuts();
        RefreshPlayback();
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = Text("视频和音频", "Video and audio") +
                "|*.mp4;*.mkv;*.mov;*.avi;*.wmv;*.mpg;*.mpeg;*.flv;*.rm;*.rmvb;*.webm;*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus|" +
                Text("所有文件", "All files") + "|*.*"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        if (Current.MultipleWindows && media is not null)
            ((App)Application.Current).OpenPlayer(dialog.FileName);
        else
            OpenFile(dialog.FileName);
    }

    private void OpenFile(string path)
    {
        if (!File.Exists(path))
        {
            MessageBox.Show(this, Text("无法读取文件。", "The file could not be read."), "Mori Player",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            singleClick.Stop();
            if (player is null)
            {
                Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
                engine ??= new LibVLC("--no-video-title-show", "--no-sub-autodetect-file");
                player = new MediaPlayer(engine);
                player.EnableMouseInput = false;
                player.EnableKeyInput = false;
                Video.MediaPlayer = player;
            }

            SavePosition();
            player.Stop();
            seeking = false;
            player.Media = null;
            media?.Dispose();
            media = null;
            currentPath = Path.GetFullPath(path);
            var file = new FileInfo(currentPath);
            mediaIdentity = new(file.Length, file.LastWriteTimeUtc.Ticks, 0, DateTime.UtcNow);
            pendingResume = Current.RememberPosition && Current.Positions.TryGetValue(currentPath, out var previous)
                && previous.Bytes == mediaIdentity.Bytes && previous.Modified == mediaIdentity.Modified
                ? previous.Milliseconds : 0;
            nextPositionSave = DateTime.UtcNow.AddSeconds(5);
            playbackError = false;
            awaitingVideoSize = !manuallySized;
            media = new Media(engine!, currentPath, FromType.FromPath);
            Title = $"{Path.GetFileName(path)} — Mori Player";
            Welcome.Visibility = Visibility.Collapsed;
            Video.Visibility = Visibility.Visible;
            UpdateControlsHost();
            player.Media = media;
            player.Volume = (int)VolumeSlider.Value;
            if (!player.Play())
                ShowPlaybackError(Text("无法开始播放", "Playback could not start"));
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
        singleClick.Stop();
        playbackError = true;
        player?.Stop();
        Video.Visibility = Visibility.Hidden;
        UpdateControlsHost();
        Welcome.Visibility = Visibility.Visible;
        Message.Text = $"{reason}\n{Path.GetFileName(currentPath)}";
    }

    private void RefreshPlayback()
    {
        if (player?.State == VLCState.Error && refresh.IsEnabled)
            ShowPlaybackError(Text("无法播放此文件", "This file could not be played"));

        if (player?.State == VLCState.Ended)
            ClearPosition();

        bool open = media is not null && Welcome.Visibility == Visibility.Collapsed;
        bool canSeek = open && player!.IsSeekable && player.Length > 0;
        if (open && awaitingVideoSize)
            TryApplyVideoSize();
        if (canSeek && pendingResume > 0)
        {
            if (Current.RememberPosition && pendingResume < player!.Length)
                player.Time = pendingResume;
            pendingResume = 0;
        }
        if (open && DateTime.UtcNow >= nextPositionSave)
        {
            SavePosition();
            nextPositionSave = DateTime.UtcNow.AddSeconds(5);
        }
        PlayButton.IsEnabled = open;
        StopButton.IsEnabled = open;
        PlayButton.Content = player?.IsPlaying == true ? Text("暂停", "Pause") : Text("播放", "Play");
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

    private void SavePosition()
    {
        if (!Current.RememberPosition || playbackError || pendingResume > 0 || currentPath is null || mediaIdentity is null)
            return;
        if (player?.State == VLCState.Ended)
        {
            ClearPosition();
            return;
        }
        if (player is not { State: VLCState.Playing or VLCState.Paused, IsSeekable: true })
            return;
        long time = player.Time;
        if (time < 1000)
        {
            ClearPosition();
            return;
        }
        if (Current.Positions.TryGetValue(currentPath, out var last) && last.Milliseconds == time &&
            last.Modified == mediaIdentity.Modified && last.Bytes == mediaIdentity.Bytes)
            return;
        Current.Positions[currentPath] = mediaIdentity with { Milliseconds = time, Saved = DateTime.UtcNow };
        if (Current.Positions.Count > 200)
            Current.Positions.Remove(Current.Positions.MinBy(entry => entry.Value.Saved).Key);
        SaveLater();
    }

    private void ClearPosition()
    {
        if (Current.RememberPosition && currentPath is not null && Current.Positions.Remove(currentPath))
            SaveLater();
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
        {
            SavePosition();
            player.SetPause(true);
            ShowPlaybackHint(Text("暂停", "Paused"));
        }
        else if (player.State == VLCState.Paused)
        {
            player.SetPause(false);
            ApplyRate();
            ShowPlaybackHint(Text("播放", "Playing"));
        }
        else if (player.State is not (VLCState.Opening or VLCState.Buffering))
        {
            if (player.State == VLCState.Ended)
                player.Stop();
            if (!player.Play())
                ShowPlaybackError(Text("无法开始播放", "Playback could not start"));
            else
            {
                ApplyRate();
                refresh.Start();
                ShowPlaybackHint(Text("播放", "Playing"));
            }
        }
        RefreshPlayback();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        singleClick.Stop();
        pendingResume = 0;
        ClearPosition();
        player?.Stop();
        seeking = false;
        RefreshPlayback();
    }

    private long SkipInterval => Current.SkipSeconds * 1000L;
    private void OnBack(object sender, RoutedEventArgs e) => Skip(-SkipInterval);
    private void OnForward(object sender, RoutedEventArgs e) => Skip(SkipInterval);

    private void Skip(long milliseconds)
    {
        if (player is { IsSeekable: true, Length: > 0 })
            player.Time = Math.Clamp(player.Time + milliseconds, 0, player.Length);
        RefreshPlayback();
    }

    private void OnSeekPreview(object sender, MouseButtonEventArgs e)
    {
        if (!SeekSlider.IsEnabled)
            return;
        Dispatcher.InvokeAsync(() =>
        {
            ShowSeekHint();
            if (!seeking)
                Restart(hideSeekHint);
        }, DispatcherPriority.Input);
    }

    private void OnSeekStart(object sender, DragStartedEventArgs e)
    {
        seeking = true;
        hideSeekHint.Stop();
        ShowSeekHint();
    }

    private void OnSeekEnd(object sender, DragCompletedEventArgs e)
    {
        if (!seeking)
            return;
        seeking = false;
        if (!e.Canceled && player?.IsSeekable == true)
            player.Time = (long)SeekSlider.Value;
        seekHint.IsOpen = false;
    }

    private void OnSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingProgress || PositionText is null)
            return;
        PositionText.Text = FormatTime((long)e.NewValue);
        if (seeking)
            ShowSeekHint();
        if (!seeking && player?.IsSeekable == true)
            player.Time = (long)e.NewValue;
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText is not null)
            VolumeText.Text = $"{e.NewValue:0}%";
        if (player is not null)
            player.Volume = (int)e.NewValue;
        if (loaded && !Current.FixedVolume)
        {
            Current.LastVolume = (int)e.NewValue;
            SaveLater();
        }
    }

    private void OnRateChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyRate();
        if (loaded && media is not null && RateBox.SelectedIndex >= 0)
        {
            SpeedHintText.Text = $"{Rates[RateBox.SelectedIndex]:0.##}×";
            SpeedHint.Visibility = Visibility.Visible;
            Restart(hideSpeedHint);
        }
    }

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

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            OnOpen(sender, e);
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && Current.MultipleWindows)
        {
            if (!e.IsRepeat)
                ((App)Application.Current).OpenPlayer();
        }
        else if (e.Key == Key.F11 || (e.Key == Key.Escape && fullscreen))
            ToggleFullscreen();
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
                TogglePlayback();
        }
        else if (Keyboard.Modifiers != ModifierKeys.None ||
            (RateBox.IsDropDownOpen && e.Key != Key.Space))
            return;
        else
        {
            switch (e.Key)
            {
                case Key.Left: Skip(-SkipInterval); break;
                case Key.Right: Skip(SkipInterval); break;
                case Key.Up: VolumeSlider.Value += 5; break;
                case Key.Down: VolumeSlider.Value -= 5; break;
                case Key.A: RateBox.SelectedIndex = Math.Min(Rates.Length - 1, RateBox.SelectedIndex + 1); break;
                case Key.S: RateBox.SelectedIndex = Math.Max(0, RateBox.SelectedIndex - 1); break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        refresh.Stop();
        singleClick.Stop();
        hideControls.Stop();
        hidePlaybackHint.Stop();
        hideSpeedHint.Stop();
        hideSeekHint.Stop();
        seekHint.IsOpen = false;
        Changed -= ApplySettings;
        mainSource?.RemoveHook(OnMainWindowMessage);
        SavePosition();
        Flush();
        player?.Stop();
        Video.MediaPlayer = null;
        player?.Dispose();
        media?.Dispose();
        engine?.Dispose();
    }


}
