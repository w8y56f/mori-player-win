using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow
{
    private const double HistoryDockThreshold = 920;
    private const double CompactControlsThreshold = 780;
    private bool awaitingHistoryStart;
    private bool recordHistoryOnStart;
    private bool closeHistoryAfterStart;
    private bool historyCurrentFileActive;
    private PlaybackHistoryEntry? historySession;

    private sealed record HistoryRow(string FilePath, string FileName, string Details, string RemoveLabel)
    {
        public string AccessibleName => $"{FileName}, {Details}";
    }

    private void BeginHistorySession(bool fromHistory)
    {
        awaitingHistoryStart = true;
        recordHistoryOnStart = Current.RememberHistory;
        closeHistoryAfterStart = fromHistory && HistoryPanel.Parent != HistoryDockHost;
    }

    private void UpdatePlaybackHistory(VLCState? state)
    {
        bool active = state is VLCState.Opening or VLCState.Buffering or VLCState.Playing or VLCState.Paused;
        bool activeChanged = historyCurrentFileActive != active;
        historyCurrentFileActive = active;

        bool started = awaitingHistoryStart && player is { } activePlayer && state switch
        {
            VLCState.Playing or VLCState.Paused => activePlayer.AudioTrackCount > 0 || activePlayer.VideoTrackCount > 0,
            VLCState.Ended => activePlayer.Length > 0,
            _ => false
        };
        if (started)
        {
            awaitingHistoryStart = false;
            if (recordHistoryOnStart && Current.RememberHistory && currentPath is { } path && mediaIdentity is { } identity)
            {
                historySession = new PlaybackHistoryEntry(DateTime.UtcNow, identity.Bytes, identity.Modified);
                Current.History[path] = historySession;
                if (Current.History.Count > HistoryLimit)
                    Current.History.Remove(Current.History.MinBy(entry => entry.Value.LastPlayedUtc).Key);
                SaveHistory();
            }
            if (closeHistoryAfterStart && HistoryPanel.Parent != HistoryDockHost && HistoryPanel.Visibility == Visibility.Visible)
                SetHistoryOpen(false);
            closeHistoryAfterStart = false;
        }
        else if (state == VLCState.Ended)
        {
            awaitingHistoryStart = false;
            closeHistoryAfterStart = false;
        }

        if (state == VLCState.Ended && historySession is { } session)
        {
            historySession = null;
            if (Current.RememberHistory && currentPath is { } finishedPath &&
                Current.History.TryGetValue(finishedPath, out var latest) && ReferenceEquals(latest, session))
            {
                Current.History[finishedPath] = session with { Completed = true };
                SaveHistory();
            }
        }

        if (activeChanged)
            RefreshHistoryList();
    }

    private void OnHistoryRemoved(string? path)
    {
        if (path is null || StringComparer.OrdinalIgnoreCase.Equals(path, currentPath))
        {
            historySession = null;
            recordHistoryOnStart = false;
        }
    }

    private static void SaveHistory()
    {
        SaveLater();
        NotifyHistoryChanged();
    }

    private void OnToggleHistory(object sender, RoutedEventArgs e) => SetHistoryOpen(HistoryPanel.Visibility != Visibility.Visible);
    private void OnCloseHistory(object sender, RoutedEventArgs e) => SetHistoryOpen(false);

    private void SetHistoryOpen(bool open)
    {
        if (open && !Current.RememberHistory)
            return;

        HistoryMessage.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateHistoryLayout();
        UpdateHistoryLabels();
        if (open)
        {
            hideControls.Stop();
            Dispatcher.InvokeAsync(FocusHistory, DispatcherPriority.Input);
        }
        else
        {
            if (HistoryButton.IsVisible)
                HistoryButton.Focus();
            if (fullscreen)
                Restart(hideControls);
        }
    }

    private void OnPlayerLayoutSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            UpdateHistoryLayout();
    }

    private void OnControlsBarSizeChanged(object sender, SizeChangedEventArgs e) => UpdateHistoryDrawerMargin();

    private void UpdateHistoryLayout()
    {
        bool compact = PlayerLayout.ActualWidth < CompactControlsThreshold;
        Grid.SetRow(SecondaryControls, compact ? 1 : 0);
        Grid.SetColumn(SecondaryControls, compact ? 0 : 4);
        Grid.SetColumnSpan(SecondaryControls, compact ? 5 : 1);
        SecondaryControls.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(WaveformRow, compact ? 2 : 1);

        if (HistoryPanel.Visibility != Visibility.Visible)
            return;

        Panel host = !fullscreen && PlayerLayout.ActualWidth >= HistoryDockThreshold ? HistoryDockHost
            : Video.Visibility == Visibility.Visible ? VideoOverlay : MediaArea;
        if (HistoryPanel.Parent != host)
        {
            bool focused = HistoryPanel.IsKeyboardFocusWithin;
            (HistoryPanel.Parent as Panel)?.Children.Remove(HistoryPanel);
            host.Children.Add(HistoryPanel);
            if (focused)
                Dispatcher.InvokeAsync(FocusHistory, DispatcherPriority.Input);
        }
        UpdateHistoryDrawerMargin();
    }

    private void UpdateHistoryDrawerMargin() => HistoryPanel.Margin =
        new Thickness(0, 0, 0, fullscreen && HistoryPanel.Parent == VideoOverlay ? ControlsBar.ActualHeight : 0);

    private void ApplyHistorySetting()
    {
        HistoryButton.Visibility = Current.RememberHistory ? Visibility.Visible : Visibility.Collapsed;
        if (!Current.RememberHistory)
        {
            pendingResume = 0;
            if (HistoryPanel.Visibility == Visibility.Visible)
                SetHistoryOpen(false);
            HistoryList.ItemsSource = null;
        }
        UpdateHistoryLabels();
    }

    private void UpdateHistoryLabels()
    {
        HistoryTitle.Text = Text("播放历史", "Playback history");
        HistoryEmpty.Text = Text("暂无播放记录", "No playback history yet");
        ClearHistoryItem.Header = Text("清除播放历史…", "Clear playback history…");
        DisableHistoryItem.Header = Text("关闭播放历史记录", "Disable recording playback history");
        SetButtonLabel(HistoryMenuButton, Text("历史选项", "History options"));
        SetButtonLabel(HistoryCloseButton, Text("关闭播放历史", "Close playback history"));
        SetButtonLabel(HistoryButton, HistoryPanel.Visibility == Visibility.Visible
            ? Text("隐藏播放历史", "Hide playback history") : Text("播放历史", "Playback history"));
        AutomationProperties.SetName(HistoryList, HistoryTitle.Text);
        RefreshHistoryList();
    }

    private void RefreshHistoryList()
    {
        if (HistoryPanel.Visibility != Visibility.Visible)
            return;

        var rows = Current.History.OrderByDescending(entry => entry.Value.LastPlayedUtc)
            .Select(entry => CreateHistoryRow(entry.Key, entry.Value)).ToArray();
        HistoryEmpty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistoryItem.IsEnabled = rows.Length > 0;
        if (HistoryList.ItemsSource is HistoryRow[] previous && previous.SequenceEqual(rows))
            return;

        string? selected = (HistoryList.SelectedItem as HistoryRow)?.FilePath;
        bool focused = HistoryList.IsKeyboardFocusWithin;
        HistoryList.ItemsSource = rows;
        HistoryList.SelectedItem = rows.FirstOrDefault(row => StringComparer.OrdinalIgnoreCase.Equals(row.FilePath, selected));
        if (focused)
            FocusHistory();
    }

    private HistoryRow CreateHistoryRow(string path, PlaybackHistoryEntry entry)
    {
        string? status = null;
        if (historyCurrentFileActive && !playbackError && StringComparer.OrdinalIgnoreCase.Equals(currentPath, path))
            status = Text("当前文件", "Current file");
        else if (entry.Completed)
            status = Text("已播完", "Finished");
        else if (RememberPlaybackPosition && Current.Positions.TryGetValue(path, out var position) &&
            position.Bytes == entry.Bytes && position.Modified == entry.Modified && position.Milliseconds > 0)
            status = Text($"续播 {FormatTime(position.Milliseconds)}", $"Resume at {FormatTime(position.Milliseconds)}");

        string details = entry.LastPlayedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        if (status is not null)
            details += $" · {status}";
        string name = Path.GetFileName(path);
        return new HistoryRow(path, name, details, Text($"从历史移除 {name}", $"Remove {name} from history"));
    }

    private void FocusHistory()
    {
        if (HistoryPanel.Visibility != Visibility.Visible)
            return;
        if (HistoryList.Items.Count == 0)
        {
            HistoryCloseButton.Focus();
            return;
        }
        if (HistoryList.SelectedIndex < 0)
            HistoryList.SelectedIndex = 0;
        HistoryList.ScrollIntoView(HistoryList.SelectedItem);
        HistoryList.UpdateLayout();
        (HistoryList.ItemContainerGenerator.ContainerFromIndex(HistoryList.SelectedIndex) as ListBoxItem)?.Focus();
    }

    private void OnHistoryRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(HistoryList, source) is ListBoxItem { DataContext: HistoryRow row })
        {
            PlayHistoryRow(row);
            e.Handled = true;
        }
    }

    private void PlayHistoryRow(HistoryRow row)
    {
        HistoryMessage.Visibility = Visibility.Collapsed;
        if (!File.Exists(row.FilePath))
        {
            HistoryMessage.Text = Text("文件不可用。请检查文件位置或磁盘连接。",
                "File unavailable. Check its location or drive connection.");
            HistoryMessage.Visibility = Visibility.Visible;
            return;
        }
        if (!playbackError && StringComparer.OrdinalIgnoreCase.Equals(currentPath, row.FilePath))
            return;
        OpenFile(row.FilePath, fromHistory: true);
    }

    private void OnRemoveHistoryEntry(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HistoryRow row })
        {
            HistoryMessage.Visibility = Visibility.Collapsed;
            RemoveHistory(row.FilePath);
            FocusHistory();
        }
    }

    private void OnHistoryMenu(object sender, RoutedEventArgs e)
    {
        var menu = HistoryMenuButton.ContextMenu;
        menu.PlacementTarget = HistoryMenuButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnDisableHistory(object sender, RoutedEventArgs e) => ConfirmDisableHistory(this, showSettingsHint: true);

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Text("清除所有播放历史？媒体文件和已保存的播放位置会保留。",
                "Clear all playback history? Media files and saved playback positions will be kept."),
                HistoryTitle.Text, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        HistoryMessage.Visibility = Visibility.Collapsed;
        RemoveHistory(null);
        FocusHistory();
    }
}
