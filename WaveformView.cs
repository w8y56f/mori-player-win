using System.Windows;
using System.Windows.Media;

namespace MoriPlayer;

public sealed class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty WaveBrushProperty = DependencyProperty.Register(
        nameof(WaveBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PlayheadBrushProperty = DependencyProperty.Register(
        nameof(PlayheadBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    private AudioWaveform? waveform;
    private StreamGeometry? waveGeometry;
    private Size geometrySize;
    private double geometryDuration;

    public double Position { get => (double)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public double Duration { get => (double)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
    public Brush WaveBrush { get => (Brush)GetValue(WaveBrushProperty); set => SetValue(WaveBrushProperty, value); }
    public Brush PlayheadBrush { get => (Brush)GetValue(PlayheadBrushProperty); set => SetValue(PlayheadBrushProperty, value); }

    internal AudioWaveform? Waveform
    {
        get => waveform;
        set
        {
            waveform = value;
            waveGeometry = null;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Waveform is not { } data || ActualWidth < 1 || ActualHeight < 1)
            return;

        double duration = Duration > 1 ? Duration : data.DurationMilliseconds;
        if (waveGeometry is null || geometrySize != RenderSize || geometryDuration != duration)
        {
            waveGeometry = BuildWaveGeometry(data, duration);
            geometrySize = RenderSize;
            geometryDuration = duration;
        }

        var wavePen = new Pen(WaveBrush, 1);
        double center = ActualHeight / 2;
        drawing.DrawLine(wavePen, new Point(0, center), new Point(ActualWidth, center));
        drawing.DrawGeometry(null, wavePen, waveGeometry);
        double playhead = Math.Clamp(Position / duration, 0, 1) * ActualWidth;
        drawing.DrawLine(new Pen(PlayheadBrush, 1.5), new Point(playhead, 0), new Point(playhead, ActualHeight));
    }

    private StreamGeometry BuildWaveGeometry(AudioWaveform data, double duration)
    {
        double waveWidth = Math.Min(data.DurationMilliseconds / duration, 1) * ActualWidth;
        int columns = Math.Max(1, (int)Math.Ceiling(waveWidth));
        double samplesPerColumn = duration / data.DurationMilliseconds * data.Peaks.Length / ActualWidth;
        double center = ActualHeight / 2;
        float scale = Math.Max(0.04f, data.Peaks.Max());
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            for (int column = 0; column < columns; column++)
            {
                int start = Math.Min((int)(column * samplesPerColumn), data.Peaks.Length - 1);
                int end = Math.Min(Math.Max(start + 1, (int)Math.Ceiling((column + 1) * samplesPerColumn)), data.Peaks.Length);
                float peak = 0;
                for (int i = start; i < end; i++)
                    peak = Math.Max(peak, data.Peaks[i]);
                if (peak == 0)
                    continue;
                double x = Math.Min(column + 0.5, waveWidth);
                double height = Math.Sqrt(peak / scale) * (center - 2);
                path.BeginFigure(new Point(x, center - height), false, false);
                path.LineTo(new Point(x, center + height), true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
