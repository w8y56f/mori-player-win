using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Geometry = System.Windows.Media.Geometry;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow : Window
{
    private static readonly Geometry PlayGlyph = CreateGlyph("M6,3 L19,11 6,19 Z");
    private static readonly Geometry PauseGlyph = CreateGlyph("M5,3 H9 V19 H5 Z M13,3 H17 V19 H13 Z");
    private static readonly Geometry VolumeGlyph = CreateGlyph("M2,8 H6 L11,4 V20 L6,16 H2 Z M14,8 Q18,12 14,16 M17,5 Q23,12 17,19");
    private static readonly Geometry MutedGlyph = CreateGlyph("M2,8 H6 L11,4 V20 L6,16 H2 Z M15,9 L21,15 M21,9 L15,15");
    private int restoreVolume = 70;
    private static readonly Geometry PinGlyph = CreateGlyph("M6,3 H16 Q18,3 17,5 L14,8 V12 L17,15 Q19,18 16,18 H12 V23 L11,25 10,23 V18 H6 Q3,18 5,15 L8,12 V8 L5,5 Q4,3 6,3 Z");
    private static readonly Geometry EnterFullscreenGlyph = CreateGlyph("M3,9 V3 H9 M3,3 L9,9 M13,13 L19,19 M13,19 H19 V13");
    private static readonly Geometry ExitFullscreenGlyph = CreateGlyph("M3,3 L9,9 M3,9 H9 V3 M13,19 V13 H19 M13,13 L19,19");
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
    private long displayedDuration;
    public MainWindow(string? startupPath)
    {
        InitializeComponent();
        restoreVolume = Current.LastAudibleVolume;
        ContextMenu = MakeContextMenu();
        VideoInput.ContextMenu = MakeContextMenu();
        ControlsBar.ContextMenu = MakeContextMenu();
        PinIcon.Data = PinGlyph;
        Activated += OnPlayerActivationChanged;
        Deactivated += OnPlayerActivationChanged;
        UpdateFocusAppearance();
        VolumeSlider.Value = Current.FixedVolume ? Current.InitialVolume : Current.LastVolume;
        Changed += ApplySettings;
        HistoryChanged += RefreshHistoryList;
        HistoryRemoved += OnHistoryRemoved;
        ApplySettings();
        RateBox.ItemsSource = Rates.Select(rate => $"{rate:F2}×").ToArray();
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
            ApplyTitleBar(this);
            mainSource = PresentationSource.FromVisual(this) as HwndSource;
            mainSource?.AddHook(OnMainWindowMessage);
        };
    }

    private ContextMenu MakeContextMenu()
    {
        var menu = new ContextMenu();
        var settings = new MenuItem();
        var checkForUpdates = new MenuItem();
        var topmost = new MenuItem { IsCheckable = true };
        var play = new MenuItem();
        var mute = new MenuItem();
        var newWindow = new MenuItem { InputGestureText = "Ctrl+N" };
        settings.Click += (_, _) => ((App)Application.Current).OpenSettings(this);
        checkForUpdates.Click += (_, _) => ((App)Application.Current).CheckForUpdates(this);
        topmost.Click += (_, _) => ToggleTopmost();
        play.Click += OnPlay;
        mute.Click += OnMute;
        newWindow.Click += (_, _) => ((App)Application.Current).OpenPlayer();
        menu.Items.Add(settings);
        menu.Items.Add(checkForUpdates);
        menu.Items.Add(topmost);
        menu.Items.Add(play);
        menu.Items.Add(mute);
        menu.Items.Add(newWindow);
        menu.Opened += (_, _) =>
        {
            settings.Header = Text("设置…", "Settings...");
            checkForUpdates.Header = Text("检查更新…", "Check for updates…");
            topmost.Header = Topmost ? Text("取消置顶", "Unpin window") : Text("置顶窗口", "Pin window");
            topmost.IsChecked = Topmost;
            play.Header = player?.IsPlaying == true ? Text("暂停", "Pause") : Text("播放", "Play");
            play.IsEnabled = media is not null && Welcome.Visibility == Visibility.Collapsed;
            mute.Header = VolumeSlider.Value < 1 ? Text("取消静音", "Unmute") : Text("静音", "Mute");
            newWindow.Header = Text("新建播放窗口", "New player window");
            newWindow.Visibility = Current.MultipleWindows ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    private void ApplySettings()
    {
        SetButtonLabel(OpenButton, Text("打开文件", "Open file"), "Ctrl+O");
        WelcomeOpen.Content = Text("打开文件", "Open file");
        SetButtonLabel(StopButton, Text("停止", "Stop"));
        BackSeconds.Text = ForwardSeconds.Text = Current.SkipSeconds.ToString();
        SetButtonLabel(BackButton, Text($"快退 {Current.SkipSeconds} 秒", $"Back {Current.SkipSeconds} s"), "←");
        SetButtonLabel(ForwardButton, Text($"快进 {Current.SkipSeconds} 秒", $"Forward {Current.SkipSeconds} s"), "→");
        UpdateTopmostButton();
        System.Windows.Automation.AutomationProperties.SetName(SeekSlider, Text("播放进度", "Playback position"));
        System.Windows.Automation.AutomationProperties.SetName(VolumeSlider, Text("音量", "Volume"));
        UpdateVolumeButton();
        System.Windows.Automation.AutomationProperties.SetName(RateBox, Text("播放速度", "Playback speed"));
        UpdateWaveformLabels();
        SetButtonLabel(SubtitleButton, Text("字幕", "Subtitles"));
        ApplyHistorySetting();
        if (!playbackError)
            Message.Text = Text("打开或拖入本地视频、音频", "Open or drop a local video or audio file");
        UpdateFullscreenLabel();
        ((App)Application.Current).RefreshShortcuts();
        RefreshPlayback();
    }

    private static Geometry CreateGlyph(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    private static void SetButtonLabel(Button button, string label, string? shortcut = null)
    {
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.ToolTip = shortcut is null ? label : $"{label} ({shortcut})";
    }

    private void OnTopmost(object sender, RoutedEventArgs e) => ToggleTopmost();

    private void ToggleTopmost()
    {
        Topmost = !Topmost;
        UpdateTopmostButton();
    }

    internal void UpdateTopmostButton()
    {
        UnpinnedIcon.Visibility = Topmost ? Visibility.Collapsed : Visibility.Visible;
        PinIcon.Visibility = Topmost ? Visibility.Visible : Visibility.Collapsed;
        TopmostButton.SetResourceReference(BackgroundProperty, Topmost ? "PinnedFill" : "ButtonFill");
        TopmostButton.SetResourceReference(ForegroundProperty, Topmost ? "PinnedInk" : "Ink");
        TopmostButton.Opacity = Topmost || HasPlayerFocus ? 1 : InactiveControlOpacity;
        SetButtonLabel(TopmostButton, Topmost ? Text("取消置顶", "Disable always on top") : Text("窗口置顶", "Always on top"));
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = Text("视频和音频", "Video and audio") +
                "|" + string.Join(";", FileAssociations.VideoExtensions.Select(extension => "*" + extension)) +
                ";*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus|" +
                Text("所有文件", "All files") + "|*.*"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        if (Current.MultipleWindows && media is not null)
            ((App)Application.Current).OpenPlayer(dialog.FileName);
        else
            OpenFile(dialog.FileName);
    }

    private void OpenFile(string path, bool fromHistory = false)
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
                // A short file buffer limits audible gaps when VLC resynchronizes after a rate change.
                engine ??= new LibVLC("--no-video-title-show", "--no-sub-autodetect-file", "--file-caching=80");
                player = new MediaPlayer(engine);
                player.EnableMouseInput = false;
                player.EnableKeyInput = false;
                Video.MediaPlayer = player;
            }

            UpdatePlaybackHistory(player.State);
            SavePosition();
            awaitingHistoryStart = false;
            historySession = null;
            ClearWaveform();
            player.Stop();
            seeking = false;
            player.Media = null;
            ResetSubtitles();
            media?.Dispose();
            media = null;
            currentPath = Path.GetFullPath(path);
            var file = new FileInfo(currentPath);
            mediaIdentity = new(file.Length, file.LastWriteTimeUtc.Ticks, 0, DateTime.UtcNow);
            pendingResume = RememberPlaybackPosition && Current.Positions.TryGetValue(currentPath, out var previous)
                && previous.Bytes == mediaIdentity.Bytes && previous.Modified == mediaIdentity.Modified
                ? previous.Milliseconds : 0;
            nextPositionSave = DateTime.UtcNow.AddSeconds(5);
            playbackError = false;
            awaitingVideoSize = !manuallySized && !fromHistory;
            media = new Media(engine!, currentPath, FromType.FromPath);
            Title = $"{Path.GetFileName(path)} - Mori Player";
            Welcome.Visibility = Visibility.Collapsed;
            Video.Visibility = Visibility.Visible;
            UpdateControlsHost();
            player.Media = media;
            player.Volume = (int)VolumeSlider.Value;
            if (!player.Play())
                ShowPlaybackError(Text("无法开始播放", "Playback could not start"));
            else
            {
                BeginHistorySession(fromHistory);
                ApplyRate();
                refresh.Start();
                if (WaveformRow.Visibility == Visibility.Visible)
                    _ = StartWaveformAsync();
            }
        }
        catch (Exception error)
        {
            ShowPlaybackError(error.Message);
        }
        RefreshPlayback();
        RefreshHistoryList();
    }

    private void ShowPlaybackError(string reason)
    {
        refresh.Stop();
        singleClick.Stop();
        playbackError = true;
        awaitingHistoryStart = false;
        historySession = null;
        ClearWaveform();
        player?.Stop();
        Video.Visibility = Visibility.Hidden;
        UpdateControlsHost();
        Welcome.Visibility = Visibility.Visible;
        Message.Text = $"{reason}\n{Path.GetFileName(currentPath)}";
        RefreshHistoryList();
    }

    private void RefreshPlayback()
    {
        if (player?.State == VLCState.Error && refresh.IsEnabled)
            ShowPlaybackError(Text("无法播放此文件", "This file could not be played"));

        if (player?.State == VLCState.Ended)
            ClearPosition();
        UpdatePlaybackHistory(player?.State);

        bool open = media is not null && Welcome.Visibility == Visibility.Collapsed;
        RefreshSubtitles(open);
        bool canSeek = open && player!.IsSeekable && player.Length > 0;
        if (open && awaitingVideoSize)
            TryApplyVideoSize();
        if (canSeek && pendingResume > 0)
        {
            if (RememberPlaybackPosition && pendingResume < player!.Length)
                player.Time = pendingResume;
            pendingResume = 0;
        }
        if (open && DateTime.UtcNow >= nextPositionSave)
        {
            SavePosition();
            nextPositionSave = DateTime.UtcNow.AddSeconds(5);
        }
        PlayButton.IsEnabled = StopButton.IsEnabled = RateBox.IsEnabled = WaveformButton.IsEnabled = open;
        bool playing = player?.IsPlaying == true;
        SeekSlider.Tag = playing ? "Playing" : "Paused";
        PlayIcon.Data = playing ? PauseGlyph : PlayGlyph;
        SetButtonLabel(PlayButton, playing ? Text("暂停", "Pause") : Text("播放", "Play"), Text("空格", "Space"));
        SeekSlider.IsEnabled = BackButton.IsEnabled = ForwardButton.IsEnabled = canSeek;
        foreach (var control in new FrameworkElement[]
                 { BackButton, PlayButton, ForwardButton, StopButton, SeekSlider, RateBox, WaveformButton, SubtitleButton })
            control.Opacity = control.IsEnabled ? 1 : DisabledControlOpacity;
        UpdateTimeLabelOpacity();
        long duration = open ? Math.Max(0, player!.Length) : 0;
        displayedDuration = duration;
        long position = open && player!.State is not (VLCState.Stopped or VLCState.Ended)
            ? Math.Max(0, player.Time) : 0;
        updatingProgress = true;
        SeekSlider.Maximum = Math.Max(1, duration);
        if (!seeking)
            SeekSlider.Value = Math.Min(position, SeekSlider.Maximum);
        updatingProgress = false;
        UpdateTimeLabels((long)SeekSlider.Value);
    }

    private void SavePosition()
    {
        if (!RememberPlaybackPosition || playbackError || pendingResume > 0 || currentPath is null || mediaIdentity is null)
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
        if (Current.History.ContainsKey(currentPath))
            NotifyHistoryChanged();
    }

    private void ClearPosition()
    {
        if (RememberPlaybackPosition && currentPath is not null && Current.Positions.Remove(currentPath))
        {
            SaveLater();
            if (Current.History.ContainsKey(currentPath))
                NotifyHistoryChanged();
        }
    }

    private void UpdateTimeLabels(long position)
    {
        PositionText.Text = $"{FormatTime(position)} / {FormatTime(displayedDuration)}";
        DurationText.Text = $"−{FormatTime(Math.Max(0, displayedDuration - position))}";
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
            ShowPlaybackHint(Text("已暂停", "Paused"));
        }
        else if (player.State == VLCState.Paused)
        {
            player.SetPause(false);
            ApplyRate();
            ShowPlaybackHint(Text("正在播放", "Playing"));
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
                ShowPlaybackHint(Text("正在播放", "Playing"));
            }
        }
        RefreshPlayback();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        singleClick.Stop();
        UpdatePlaybackHistory(player?.State);
        awaitingHistoryStart = false;
        historySession = null;
        pendingResume = 0;
        ClearPosition();
        player?.Stop();
        seeking = false;
        RefreshPlayback();
        RefreshHistoryList();
    }

    private long SkipInterval => Current.SkipSeconds * 1000L;
    private void OnBack(object sender, RoutedEventArgs e) => Skip(-SkipInterval);
    private void OnForward(object sender, RoutedEventArgs e) => Skip(SkipInterval);

    private void Skip(long milliseconds)
    {
        if (player is { IsSeekable: true, Length: > 0 })
        {
            player.Time = Math.Clamp(player.Time + milliseconds, 0, player.Length);
            long seconds = Math.Abs(milliseconds) / 1000;
            string unit = seconds == 1 ? "second" : "seconds";
            ShowPlaybackHint(milliseconds < 0
                ? Text($"快退 {seconds} 秒", $"Backward {seconds} {unit}")
                : Text($"快进 {seconds} 秒", $"Forward {seconds} {unit}"));
        }
        RefreshPlayback();
    }

    private void OnSeekPreview(object sender, MouseButtonEventArgs e)
    {
        if (!SeekSlider.IsEnabled || SeekTrack is not { } track || track.Thumb.IsMouseOver)
            return;
        double target = track.ValueFromPoint(e.GetPosition(track));
        if (!double.IsFinite(target))
            return;
        SeekSlider.Focus();
        SeekSlider.Value = Math.Clamp(target, SeekSlider.Minimum, SeekSlider.Maximum);
        ShowSeekResult();
        e.Handled = true;
    }

    private void OnSeekStart(object sender, DragStartedEventArgs e)
    {
        seeking = true;
        hideSeekHint.Stop();
        ShowSeekResult();
    }

    private void OnSeekEnd(object sender, DragCompletedEventArgs e)
    {
        if (!seeking)
            return;
        seeking = false;
        if (!e.Canceled && player?.IsSeekable == true)
            player.Time = (long)SeekSlider.Value;
        if (!e.Canceled)
            ShowSeekResult();
        else
            seekHint.IsOpen = false;
    }

    private void OnSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingProgress || PositionText is null)
            return;
        UpdateTimeLabels((long)e.NewValue);
        if (seeking)
            ShowSeekResult();
        if (!seeking && player?.IsSeekable == true)
            player.Time = (long)e.NewValue;
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (e.NewValue >= 1)
            restoreVolume = (int)e.NewValue;
        if (VolumeText is not null)
        {
            UpdateVolumeButton();
            if (loaded && media is not null)
                ShowPlaybackHint($"{Text("音量", "Volume")} {VolumeText.Text}", VolumeIcon.Data);
        }
        if (player is not null)
            player.Volume = (int)e.NewValue;
        if (loaded && !Current.FixedVolume)
        {
            Current.LastVolume = (int)e.NewValue;
            Current.LastAudibleVolume = restoreVolume;
            SaveLater();
        }
    }

    private void OnMute(object sender, RoutedEventArgs e) =>
        VolumeSlider.Value = VolumeSlider.Value >= 1 ? 0 : restoreVolume;

    private void UpdateVolumeButton()
    {
        bool muted = VolumeSlider.Value < 1;
        VolumeIcon.Data = muted ? MutedGlyph : VolumeGlyph;
        SetButtonLabel(MuteButton, muted ? Text("取消静音", "Unmute") : Text("静音", "Mute"));
        VolumeText.Text = $"{(int)VolumeSlider.Value}%";
        VolumeSlider.ToolTip = VolumeText.Text;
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
        {
            if (IsSubtitleFile(path))
                LoadSubtitle(path);
            else
                OpenFile(path);
        }
        e.Handled = true;
    }

    private string? GetDroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.FirstOrDefault(path => File.Exists(path) && (!IsSubtitleFile(path) || SubtitleButton.IsEnabled))
            : null;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && RateBox.IsDropDownOpen)
            return;
        if (e.Key == Key.Escape && HistoryPanel.Visibility == Visibility.Visible)
        {
            SetHistoryOpen(false);
            e.Handled = true;
            return;
        }
        if (HistoryPanel.IsKeyboardFocusWithin && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Space or Key.Enter)
        {
            if (e.Key == Key.Enter && HistoryList.IsKeyboardFocusWithin && e.OriginalSource is not ButtonBase &&
                HistoryList.SelectedItem is HistoryRow row)
            {
                PlayHistoryRow(row);
                e.Handled = true;
            }
            return;
        }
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
                case Key.A when RateBox.IsEnabled: RateBox.SelectedIndex = Math.Min(Rates.Length - 1, RateBox.SelectedIndex + 1); break;
                case Key.S when RateBox.IsEnabled: RateBox.SelectedIndex = Math.Max(0, RateBox.SelectedIndex - 1); break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        ClearWaveform();
        refresh.Stop();
        singleClick.Stop();
        hideControls.Stop();
        hidePlaybackHint.Stop();
        hideSpeedHint.Stop();
        hideSeekHint.Stop();
        seekHint.IsOpen = false;
        Changed -= ApplySettings;
        HistoryChanged -= RefreshHistoryList;
        HistoryRemoved -= OnHistoryRemoved;
        mainSource?.RemoveHook(OnMainWindowMessage);
        SavePosition();
        Flush();
        player?.Stop();
        Video.MediaPlayer = null;
        player?.Dispose();
        media?.Dispose();
        engine?.Dispose();
        ResetSubtitles();
    }


}
