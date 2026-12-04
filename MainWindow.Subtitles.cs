using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow
{
    private static readonly string[] SubtitleExtensions =
        [".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx", ".smi", ".sami", ".ttml", ".dfxp", ".sup"];
    private static readonly Geometry SubtitleGlyph = Geometry.Parse(
        "M3,2 H19 Q21,2 21,4 V14 Q21,16 19,16 H9 L4,20 V16 H3 Q1,16 1,14 V4 Q1,2 3,2 Z M5,8 H9 M12,8 H17 M5,12 H11 M14,12 H17");
    private static readonly Regex SrtTiming = new(
        @"(?m)^(?<start>\d{1,3}:\d{2}:\d{2}[,.]\d{3})\s+-->\s+(?<end>\d{1,3}:\d{2}:\d{2}[,.]\d{3})[^\n]*\n");
    private sealed record SubtitleCue(long Start, long End, string Text);
    private readonly List<string> subtitleFiles = [];
    private readonly List<string> convertedSubtitles = [];
    private SubtitleCue[] subtitleCues = [];
    private string? activeSubtitleFile;
    private int subtitleEncoding;
    private int subtitleSize = 100;
    private bool discoverSubtitles;

    private static bool IsSubtitleFile(string path) =>
        SubtitleExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private void ResetSubtitles()
    {
        subtitleFiles.Clear();
        subtitleCues = [];
        activeSubtitleFile = null;
        discoverSubtitles = true;
        SubtitleCaption.Visibility = Visibility.Collapsed;
        foreach (string path in convertedSubtitles)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        convertedSubtitles.Clear();
    }

    private void RefreshSubtitles(bool open)
    {
        bool ready = open && player is { State: VLCState.Playing or VLCState.Paused };
        SubtitleButton.IsEnabled = ready && player!.VideoTrackCount > 0;
        if (SubtitleButton.IsEnabled && discoverSubtitles)
        {
            discoverSubtitles = false;
            try
            {
                string video = currentPath!;
                var files = Directory.EnumerateFiles(Path.GetDirectoryName(video)!)
                    .Where(path => IsSubtitleFile(path) && string.Equals(Path.GetFileNameWithoutExtension(path),
                        Path.GetFileNameWithoutExtension(video), StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => Array.FindIndex(SubtitleExtensions,
                        extension => extension.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                foreach (string path in files)
                {
                    if (Path.GetExtension(path).Equals(".sub", StringComparison.OrdinalIgnoreCase) &&
                        files.Any(file => Path.GetExtension(file).Equals(".idx", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    subtitleFiles.Add(path);
                }
                foreach (string path in subtitleFiles.ToArray())
                    if (LoadSubtitle(path, quietFailure: true))
                        break;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        long time = ready ? player!.Time : -1;
        string caption = string.Join("\n", subtitleCues.TakeWhile(cue => cue.Start <= time)
            .Where(cue => time < cue.End).Select(cue => cue.Text));
        SubtitleCaptionText.Text = caption;
        SubtitleCaptionText.FontSize = Math.Clamp(VideoOverlay.ActualHeight * 0.047, 16, 64) * subtitleSize / 100;
        SubtitleCaption.Visibility = caption.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool LoadSubtitle(string path, bool quietFailure = false)
    {
        if (!SubtitleButton.IsEnabled || player is null)
            return false;

        try
        {
            path = Path.GetFullPath(path);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            SubtitleCue[] cues = [];
            if (extension == ".srt")
            {
                cues = ReadSrt(ReadSubtitleText(path));
                if (cues.Length == 0)
                    throw new FormatException();
                player.SetSpu(-1);
            }
            else
            {
                string source = path;
                if (subtitleEncoding != 0 && extension is ".ass" or ".ssa" or ".vtt" or ".smi" or ".sami")
                {
                    source = Path.Combine(Path.GetTempPath(), $"mori-subtitle-{Guid.NewGuid():N}{extension}");
                    convertedSubtitles.Add(source);
                    File.WriteAllText(source, ReadSubtitleText(path), Encoding.UTF8);
                }
                if (!player.AddSlave(MediaSlaveType.Subtitle, new Uri(source).AbsoluteUri, true))
                    throw new FormatException();
            }
            subtitleCues = cues;
            activeSubtitleFile = path;
            if (!subtitleFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                subtitleFiles.Add(path);
            ShowPlaybackHint(Text("字幕已启用", "Subtitles enabled"), SubtitleGlyph, Path.GetFileName(path));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            if (!quietFailure)
                ShowPlaybackHint(Text("无法加载字幕", "Could not load subtitles"), SubtitleGlyph, Path.GetFileName(path));
            return false;
        }
    }

    private string ReadSubtitleText(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (subtitleEncoding != 0)
            return File.ReadAllText(path, Encoding.GetEncoding(subtitleEncoding));
        try { return File.ReadAllText(path, new UTF8Encoding(false, true)); }
        catch (DecoderFallbackException)
        {
            return File.ReadAllText(path, Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage));
        }
    }

    private static SubtitleCue[] ReadSrt(string text)
    {
        text = text.ReplaceLineEndings("\n");
        var cues = new List<SubtitleCue>();
        foreach (string block in Regex.Split(text, @"\n[ \t]*\n"))
        {
            var match = SrtTiming.Match(block);
            if (!match.Success ||
                !TimeSpan.TryParse(match.Groups["start"].Value.Replace(',', '.'), CultureInfo.InvariantCulture, out var start) ||
                !TimeSpan.TryParse(match.Groups["end"].Value.Replace(',', '.'), CultureInfo.InvariantCulture, out var end) ||
                end <= start)
                continue;
            string caption = Regex.Replace(block[(match.Index + match.Length)..], @"</?(?:b|i|u|font\b[^>]*)>", "",
                RegexOptions.IgnoreCase).Trim();
            if (caption.Length > 0)
                cues.Add(new SubtitleCue((long)start.TotalMilliseconds, (long)end.TotalMilliseconds, caption));
        }
        return cues.OrderBy(cue => cue.Start).ToArray();
    }

    private void OnSubtitleMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SubtitleButton, Placement = PlacementMode.Top };
        menu.SetResourceReference(BackgroundProperty, "Canvas");
        menu.SetResourceReference(ForegroundProperty, "Ink");
        MenuItem Add(ItemsControl parent, string label, Action? action = null, bool? selected = null)
        {
            var item = new MenuItem { Header = label.Replace("_", "__"), IsCheckable = selected.HasValue, IsChecked = selected == true };
            if (action is not null)
                item.Click += (_, _) => action();
            parent.Items.Add(item);
            return item;
        }

        Add(menu, Text("加载字幕文件…", "Load Subtitle File…"), () =>
        {
            string patterns = string.Join(";", SubtitleExtensions.Select(extension => "*" + extension));
            var dialog = new OpenFileDialog { Filter = $"{Text("字幕文件", "Subtitle files")}|{patterns}" };
            if (dialog.ShowDialog(this) == true)
                LoadSubtitle(dialog.FileName);
        });
        menu.Items.Add(new Separator());
        Add(menu, Text("关闭字幕", "Disable subtitles"), () =>
        {
            player?.SetSpu(-1);
            activeSubtitleFile = null;
            subtitleCues = [];
            SubtitleCaption.Visibility = Visibility.Collapsed;
        }, activeSubtitleFile is null && player is { Spu: < 0 });
        foreach (string path in subtitleFiles)
            Add(menu, Path.GetFileName(path), () => LoadSubtitle(path),
                string.Equals(activeSubtitleFile, path, StringComparison.OrdinalIgnoreCase));
        if (player is { } activePlayer)
        {
            foreach (var track in activePlayer.SpuDescription.Where(track => track.Id >= 0))
                Add(menu, track.Name, () =>
                {
                    if (!activePlayer.SetSpu(track.Id))
                        return;
                    activeSubtitleFile = null;
                    subtitleCues = [];
                    ShowPlaybackHint(Text("字幕已启用", "Subtitles enabled"), SubtitleGlyph, track.Name);
                }, activeSubtitleFile is null && activePlayer.Spu == track.Id);
        }
        menu.Items.Add(new Separator());
        var size = Add(menu, $"{Text("字幕大小", "Subtitle size")}: {subtitleSize}%");
        size.IsEnabled = subtitleCues.Length > 0;
        size.ToolTip = Text("选择外部 SRT 字幕后可调整大小", "Select an external SRT subtitle to adjust its size");
        foreach (int percent in new[] { 75, 100, 125, 150, 200 })
            Add(size, $"{percent}%", () => subtitleSize = percent, subtitleSize == percent);
        var encoding = Add(menu, Text("字幕编码", "Subtitle encoding"));
        foreach (var (codePage, label) in new[] { (0, Text("自动", "Automatic")), (65001, "UTF-8"), (54936, "GB18030"), (950, "Big5") })
            Add(encoding, label, () =>
            {
                subtitleEncoding = codePage;
                if (activeSubtitleFile is { } path)
                    LoadSubtitle(path);
            }, subtitleEncoding == codePage);
        SubtitleButton.ContextMenu = menu;
        menu.IsOpen = true;
    }
}
