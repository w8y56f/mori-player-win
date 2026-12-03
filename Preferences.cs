using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MoriPlayer;

internal sealed class Preferences
{
    public string Language { get; set; } = "System";
    public string Theme { get; set; } = "System";
    public int SkipSeconds { get; set; } = 5;
    public bool RememberPosition { get; set; } = true;
    public bool FixedVolume { get; set; }
    public int InitialVolume { get; set; } = 70;
    public int LastVolume { get; set; } = 70;
    public int DoubleClickMilliseconds { get; set; } = 200;
    public bool ActivateOnFirstClick { get; set; }
    public bool ReverseWheel { get; set; } = true;
    public string InitialSize { get; set; } = "Fit";
    public double LastWidth { get; set; } = 980;
    public double LastHeight { get; set; } = 630;
    public bool ExitWithLastWindow { get; set; } = true;
    public bool MultipleWindows { get; set; }
    public Dictionary<string, PlaybackPosition> Positions { get; set; } = new();
}

internal sealed record PlaybackPosition(long Bytes, long Modified, long Milliseconds, DateTime Saved);

internal static class PlayerSettings
{
#if DEBUG
    private const string Profile = "MoriPlayerDev";
#else
    private const string Profile = "MoriPlayer";
#endif
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Profile, "settings.json");
    private static readonly DispatcherTimer SaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private static bool pendingSave;

    static PlayerSettings() => SaveTimer.Tick += (_, _) => Flush();

    public static Preferences Current { get; } = Load();
    public static event Action? Changed;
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
                settings.DoubleClickMilliseconds = Math.Clamp(settings.DoubleClickMilliseconds, 100, 500);
                settings.Positions = new(settings.Positions ?? new(), StringComparer.OrdinalIgnoreCase);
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
        bool dark = Current.Theme == "Dark" || Current.Theme == "System" &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        var resources = Application.Current.Resources;
        Set("Canvas", "#141916", "#F5F7F5");
        Set("Panel", "#1C2520", "#EBF0EB");
        Set("Ink", "#E8EEE9", "#1B2920");
        Set("Muted", "#B6C4BA", "#51665A");
        Set("ButtonFill", "#27332D", "#FFFFFF");
        Set("BorderTone", "#43574B", "#B6C6BB");
        Set("Accent", "#83C5A0", "#2F6848");

        void Set(string key, string darkColor, string lightColor) =>
            resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : lightColor));
    }
}
