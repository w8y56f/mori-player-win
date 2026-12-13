using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MoriPlayer;

internal sealed class Preferences
{
    public string Language { get; set; } = "System";
    public string Theme { get; set; } = "System";
    public int SkipSeconds { get; set; } = 5;
    public bool RememberPosition { get; set; } = true;
    public bool RememberHistory { get; set; } = true;
    public bool FixedVolume { get; set; }
    public int InitialVolume { get; set; } = 70;
    public int LastVolume { get; set; } = 70;
    public int DoubleClickMilliseconds { get; set; } = 200;
    public bool ActivateOnFirstClick { get; set; }
    public bool ReverseWheel { get; set; }
    public int LastAudibleVolume { get; set; } = 70;
    public string InitialSize { get; set; } = "Fit";
    public double LastWidth { get; set; } = 980;
    public double LastHeight { get; set; } = 630;
    public bool ExitWithLastWindow { get; set; } = true;
    public bool MultipleWindows { get; set; }
    public bool AutomaticallyCheckForUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public Dictionary<string, PlaybackPosition> Positions { get; set; } = new();
    public Dictionary<string, PlaybackHistoryEntry> History { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

internal sealed record PlaybackPosition(long Bytes, long Modified, long Milliseconds, DateTime Saved);
internal sealed record PlaybackHistoryEntry(DateTime LastPlayedUtc, long Bytes, long Modified, bool Completed = false);

internal static class PlayerSettings
{
    public const int HistoryLimit = 200;
#if MORI_UPDATE_TEST
    internal const string Profile = "MoriPlayerUpdateTest";
#elif DEBUG
    internal const string Profile = "MoriPlayerDev";
#else
    internal const string Profile = "MoriPlayer";
#endif
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Profile, "settings.json");
    private static readonly DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private static bool pendingSave;
    private static bool darkTheme;
    private static bool systemDarkTheme;

    static PlayerSettings() => SaveTimer.Tick += (_, _) => Flush();

    public static Preferences Current { get; } = Load();
    public static bool RememberPlaybackPosition => Current.RememberHistory && Current.RememberPosition;
    public static event Action? Changed;
    public static event Action? HistoryChanged;
    public static event Action<string?>? HistoryRemoved;
    public static bool Chinese => Current.Language == "中文" || Current.Language == "System" &&
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase);
    public static string Text(string chinese, string english) => Chinese ? chinese : english;

    public static void NotifyChanged()
    {
        ApplyTheme();
        Changed?.Invoke();
        SaveLater();
    }

    public static void SaveLater()
    {
        pendingSave = true;
        SaveTimer.Stop();
        SaveTimer.Start();
    }

    public static void NotifyHistoryChanged() => HistoryChanged?.Invoke();

    public static bool ConfirmDisableHistory(Window owner, bool showSettingsHint = false)
    {
        var dialog = new Window
        {
            Owner = owner,
            Title = Text("是否记录播放历史", "Record playback history"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 410,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "Canvas");
        dialog.SetResourceReference(Window.ForegroundProperty, "Ink");
        dialog.SourceInitialized += (_, _) => ApplyTitleBar(dialog);

        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = Text("关闭后将清除所有播放历史和已保存的播放进度。确定关闭吗？",
                "Turning this off will clear all playback history and saved playback positions. Continue?"),
            TextWrapping = TextWrapping.Wrap
        });
        if (showSettingsHint)
        {
            content.Children.Add(new TextBlock
            {
                Text = Text("你随时可以到设置中启用。", "You can enable recording again anytime in Settings."),
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0) };
        var confirm = new Button { Content = Text("关闭记录", "Disable recording"), Padding = new Thickness(12, 5, 12, 5) };
        var cancel = new Button { Content = Text("取消", "Cancel"), IsCancel = true, IsDefault = true,
            Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0) };
        confirm.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(confirm);
        actions.Children.Add(cancel);
        content.Children.Add(actions);
        dialog.Content = content;
        dialog.Loaded += (_, _) => cancel.Focus();
        if (dialog.ShowDialog() != true)
            return false;

        SetRememberHistory(false);
        return true;
    }

    public static void SetRememberHistory(bool enabled)
    {
        if (Current.RememberHistory == enabled)
            return;

        Current.RememberHistory = enabled;
        if (!enabled)
        {
            Current.Positions.Clear();
            RemoveHistory(null);
        }
        NotifyChanged();
        if (!enabled)
            Flush();
    }

    public static void RemoveHistory(string? path)
    {
        if (path is null)
            Current.History.Clear();
        else if (!Current.History.Remove(path))
            return;

        HistoryRemoved?.Invoke(path);
        SaveLater();
        NotifyHistoryChanged();
    }

    public static void Flush()
    {
        SaveTimer.Stop();
        if (!pendingSave)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(Current));
                File.Move(temporary, FilePath, overwrite: true);
                pendingSave = false;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static Preferences Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) is { } settings)
            {
                settings.SkipSeconds = Math.Clamp(settings.SkipSeconds, 1, 60);
                settings.InitialVolume = Math.Clamp(settings.InitialVolume, 0, 100);
                settings.LastVolume = Math.Clamp(settings.LastVolume, 0, 100);
                settings.LastAudibleVolume = Math.Clamp(settings.LastAudibleVolume, 1, 100);
                settings.DoubleClickMilliseconds = Math.Clamp(settings.DoubleClickMilliseconds, 100, 500);
                settings.Positions = new(settings.Positions ?? new(), StringComparer.OrdinalIgnoreCase);
                var history = new Dictionary<string, PlaybackHistoryEntry>(StringComparer.OrdinalIgnoreCase);
                if (settings.History is not null)
                {
                    foreach (var entry in settings.History.Where(entry => entry.Value is not null)
                                 .OrderByDescending(entry => entry.Value.LastPlayedUtc))
                    {
                        if (Path.IsPathFullyQualified(entry.Key))
                            history.TryAdd(entry.Key, entry.Value);
                        if (history.Count == HistoryLimit)
                            break;
                    }
                }
                settings.History = history;
                return settings;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return new() { Positions = new(StringComparer.OrdinalIgnoreCase) };
    }

    public static void ApplyTheme()
    {
        systemDarkTheme = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0;
        darkTheme = Current.Theme == "Dark" || Current.Theme == "System" && systemDarkTheme;
        var resources = Application.Current.Resources;
        Set("Canvas", "#141916", "#F5F7F5");
        Set("Panel", "#1C2520", "#EBF0EB");
        Set("InactivePanel", "#202423", "#E7E9E7");
        Set("InactiveSeekProgress", "#9B9B9B", "#747474");
        Set("InactiveSeekTrack", "#535353", "#BEBEBE");
        Set("Ink", "#E8EEE9", "#1B2920");
        Set("Muted", "#B6C4BA", "#51665A");
        Set("ButtonFill", "#27332D", "#FFFFFF");
        Set("BorderTone", "#43574B", "#B6C6BB");
        Set("Accent", "#83C5A0", "#2F6848");
        Set("VolumeTrack", "#626864", "#D5D8D6");
        Set("PinnedFill", "#427A60", "#427A60");
        Set("PinnedInk", "#FFFFFF", "#FFFFFF");
        foreach (Window window in Application.Current.Windows)
        {
            if (window is MainWindow or SettingsWindow)
                ApplyTitleBar(window);
        }

        void Set(string key, string darkColor, string lightColor) =>
            resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(darkTheme ? darkColor : lightColor));
    }

    public static void ApplyTitleBar(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        const int immersiveDarkMode = 20;
        const int captionColor = 35;
        const int textColor = 36;
        const uint defaultColor = 0xFFFFFFFF;
        uint dark = darkTheme ? 1u : 0;
        // Native dark chrome follows Windows. Override its colors when Mori explicitly uses Dark on a Light desktop.
        bool forceDark = darkTheme && !systemDarkTheme;
        bool active = window is MainWindow player ? player.HasPlayerFocus : window.IsActive;
        uint caption = forceDark ? (active ? 0x00232323u : 0x002B2B2Bu) : defaultColor;
        uint text = forceDark ? (active ? 0x00F2F2F2u : 0x00AAAAAAu) : defaultColor;
        DwmSetWindowAttribute(handle, immersiveDarkMode, ref dark, sizeof(uint));
        DwmSetWindowAttribute(handle, captionColor, ref caption, sizeof(uint));
        DwmSetWindowAttribute(handle, textColor, ref text, sizeof(uint));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint data, int size);
}
