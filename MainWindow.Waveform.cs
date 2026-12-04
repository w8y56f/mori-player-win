using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class MainWindow
{
    private CancellationTokenSource? waveformRequest;

    private void OnToggleWaveform(object sender, RoutedEventArgs e)
    {
        bool show = WaveformRow.Visibility != Visibility.Visible;
        WaveformRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
            WaveformTimeBadge.Visibility = Visibility.Collapsed;
        UpdateWaveformLabels();
        if (show && WaveformPlot.Waveform is null && waveformRequest is null)
            _ = StartWaveformAsync();
        WaveformButton.IsEnabled = show || (media is not null && !playbackError);
    }

    private async Task StartWaveformAsync()
    {
        if (currentPath is not { } path || media is null || playbackError)
            return;

        using var request = new CancellationTokenSource();
        waveformRequest = request;
        UpdateWaveformLabels();
        AudioWaveform? waveform = null;
        try
        {
            waveform = await Task.Run(() => AudioWaveform.ReadAsync(path, request.Token), request.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }

        if (Dispatcher.HasShutdownStarted)
            return;

        await Dispatcher.InvokeAsync(() =>
        {
            if (waveformRequest != request)
                return;

            waveformRequest = null;
            WaveformPlot.Waveform = waveform;
            UpdateWaveformLabels();
        });
    }

    private void ClearWaveform()
    {
        waveformRequest?.Cancel();
        waveformRequest = null;
        WaveformPlot.Waveform = null;
        WaveformTimeBadge.Visibility = Visibility.Collapsed;
        UpdateWaveformLabels();
    }

    private void UpdateWaveformLabels()
    {
        SetButtonLabel(WaveformButton, WaveformRow.Visibility == Visibility.Visible
            ? Text("隐藏波形", "Hide waveform") : Text("显示波形", "Show waveform"));
        WaveformStatus.Visibility = WaveformPlot.Waveform is null ? Visibility.Visible : Visibility.Collapsed;
        WaveformStatus.Text = waveformRequest is null
            ? Text("无法生成此文件的音频波形", "Audio waveform unavailable")
            : Text("正在生成音频波形…", "Generating audio waveform…");
    }

    private bool CanUseWaveform => WaveformPlot.Waveform is not null && SeekSlider.IsEnabled && WaveformPlot.ActualWidth > 0;

    private double GetWaveformPosition(double x) => Math.Clamp(x / WaveformPlot.ActualWidth, 0, 1) * SeekSlider.Maximum;

    private void OnWaveformHover(object sender, MouseEventArgs e) => ShowWaveformHover(e.GetPosition(WaveformPlot).X);

    private void ShowWaveformHover(double x)
    {
        if (!CanUseWaveform)
            return;

        WaveformTimeText.Text = FormatTime((long)GetWaveformPosition(x));
        WaveformTimeBadge.Visibility = Visibility.Visible;
        WaveformTimeBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double badgeWidth = WaveformTimeBadge.DesiredSize.Width;
        double left = Math.Clamp(x - badgeWidth / 2, 0, Math.Max(0, WaveformPlot.ActualWidth - badgeWidth));
        Canvas.SetLeft(WaveformTimeBadge, left);
    }

    private void OnWaveformLeave(object sender, MouseEventArgs e) => WaveformTimeBadge.Visibility = Visibility.Collapsed;

    private void OnWaveformSeek(object sender, MouseButtonEventArgs e)
    {
        if (!CanUseWaveform)
            return;

        SeekSlider.Value = GetWaveformPosition(e.GetPosition(WaveformPlot).X);
        e.Handled = true;
    }
}
