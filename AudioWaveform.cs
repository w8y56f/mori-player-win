using System.IO;
using LibVLCSharp.Shared;

namespace MoriPlayer;

internal sealed record AudioWaveform(float[] Peaks, double DurationMilliseconds)
{
    private const int SampleRate = 8000;
    private const int MaxPeaks = 8192;

    public static async Task<AudioWaveform?> ReadAsync(string path, CancellationToken cancellation)
    {
        string pcmPath = Path.Combine(Path.GetTempPath(), $"MoriWaveform-{Guid.NewGuid():N}.wav");
        try
        {
            using var engine = new LibVLC("--no-video", "--no-spu");
            using var media = new Media(engine, path, FromType.FromPath);
            using var decoder = new MediaPlayer(engine);
            string output = pcmPath.Replace('\\', '/');
            media.AddOption($":sout=#transcode{{acodec=s16l,channels=1,samplerate={SampleRate}}}:std{{access=file,mux=wav,dst=\"{output}\"}}");
            media.AddOption(":no-sout-video");
            media.AddOption(":no-sout-spu");

            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            decoder.EndReached += (_, _) => finished.TrySetResult(true);
            decoder.EncounteredError += (_, _) => finished.TrySetResult(false);
            cancellation.ThrowIfCancellationRequested();
            if (!decoder.Play(media))
                return null;

            bool decoded;
            try
            {
                decoded = await finished.Task.WaitAsync(cancellation).ConfigureAwait(false);
            }
            finally
            {
                decoder.Stop();
            }
            return decoded && File.Exists(pcmPath) ? ReadPeaks(pcmPath, cancellation) : null;
        }
        finally
        {
            try { File.Delete(pcmPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static AudioWaveform? ReadPeaks(string path, CancellationToken cancellation)
    {
        using var stream = File.OpenRead(path);
        using var pcm = new BinaryReader(stream);
        if (stream.Length < 12 || pcm.ReadUInt32() != 0x46464952) // RIFF
            return null;
        stream.Position += 4;
        if (pcm.ReadUInt32() != 0x45564157) // WAVE
            return null;

        while (stream.Position + 8 <= stream.Length)
        {
            uint chunk = pcm.ReadUInt32();
            long size = Math.Min(pcm.ReadUInt32(), stream.Length - stream.Position);
            if (chunk != 0x61746164) // data
            {
                stream.Position += size + (size & 1);
                continue;
            }

            long sampleCount = size / sizeof(short);
            if (sampleCount == 0)
                return null;

            var peaks = new float[Math.Min(sampleCount, MaxPeaks)];
            long sample = 0;
            for (int i = 0; i < peaks.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                long end = (i + 1L) * sampleCount / peaks.Length;
                int peak = 0;
                for (; sample < end; sample++)
                    peak = Math.Max(peak, Math.Abs((int)pcm.ReadInt16()));
                peaks[i] = peak / 32768f;
            }
            return new AudioWaveform(peaks, sampleCount * 1000d / SampleRate);
        }
        return null;
    }
}
