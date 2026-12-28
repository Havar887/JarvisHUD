using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal sealed class MicrophoneCapture : IAsyncDisposable
{
    public const int SampleRate = 16000;
    private const int FrameMilliseconds = 40;
    public const int FrameBytes = SampleRate * FrameMilliseconds / 1000 * sizeof(short);

    private const int StartTimeoutFrames = 7000 / FrameMilliseconds;
    private const int MaxCommandFrames = 10000 / FrameMilliseconds;
    private const int EndSilenceFrames = 1200 / FrameMilliseconds;
    private const int LeadingFrames = 320 / FrameMilliseconds;
    private const int SavedSilenceFrames = 320 / FrameMilliseconds;
    private const int StartVoiceFrames = 2;
    private const double MinimumVoiceLevel = 0.004;

    private readonly Process? process;
    private readonly WindowsMicrophone? windows;
    private readonly Stream input = Stream.Null;

    public MicrophoneCapture()
    {
        if (OperatingSystem.IsWindows())
        {
            windows = new WindowsMicrophone();
            return;
        }
        string? device = Environment.GetEnvironmentVariable("JARVISHUD_MIC_DEVICE");
        var start = new ProcessStartInfo
        {
            FileName = "arecord",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "-q", "-D", string.IsNullOrWhiteSpace(device) ? "default" : device,
                     "-f", "S16_LE", "-c", "1", "-r", SampleRate.ToString(), "-t", "raw", "-" })
            start.ArgumentList.Add(argument);

        try
        {
            process = Process.Start(start) ?? throw new IOException("Не удалось открыть микрофон.");
            input = process.StandardOutput.BaseStream;
        }
        catch (Win32Exception ex)
        {
            throw new IOException("Не удалось запустить arecord для записи микрофона.", ex);
        }
    }

    public async Task ReadFrameAsync(byte[] frame, CancellationToken cancellationToken = default)
    {
        try
        {
            if (windows != null)
            {
                await windows.ReadAsync(frame, cancellationToken);
                return;
            }
            int read = await input.ReadAtLeastAsync(frame, FrameBytes, false, cancellationToken)
                .AsTask().WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
            if (read != FrameBytes)
                throw new IOException("Поток микрофона закрылся. Проверьте выбранный аудиовход.");
        }
        catch (TimeoutException ex)
        {
            throw new IOException("Микрофон перестал передавать звук. Проверьте подключение.", ex);
        }
    }

    private async Task<byte[]> ReadWakeWordTailAsync(double voiceLevel, CancellationToken cancellationToken)
    {
        var frame = new byte[FrameBytes];
        using var tail = new MemoryStream();
        int quietFrames = 0;

        // Vosk can report the keyword before its last syllable leaves the input stream.
        for (int elapsed = 0; elapsed < 480; elapsed += FrameMilliseconds)
        {
            await ReadFrameAsync(frame, cancellationToken);
            tail.Write(frame);
            quietFrames = GetLevel(frame) < voiceLevel ? quietFrames + 1 : 0;
            if (quietFrames * FrameMilliseconds >= 120)
                return [];
        }
        // With no pause after the wake word, these frames can contain the start of the command.
        return tail.ToArray();
    }

    public async Task<byte[]?> RecordCommandAsync(double ambientLevel, bool afterWakeWord,
        CancellationToken cancellationToken = default)
    {
        double voiceLevel = GetVoiceThreshold(ambientLevel);
        using var recording = new MemoryStream();
        var frame = new byte[FrameBytes];
        byte[] tail = afterWakeWord ? await ReadWakeWordTailAsync(voiceLevel, cancellationToken) : [];
        recording.Write(tail);
        int initialVoiceFrames = Math.Min(tail.Length / FrameBytes, StartVoiceFrames);

        for (int waited = 0; waited < StartTimeoutFrames && initialVoiceFrames < StartVoiceFrames; waited++)
        {
            await ReadFrameAsync(frame, cancellationToken);
            recording.Write(frame);
            initialVoiceFrames = GetLevel(frame) >= voiceLevel ? initialVoiceFrames + 1 : 0;
        }

        if (initialVoiceFrames < StartVoiceFrames)
            return null;

        // Keep quiet consonants and syllables immediately before the speech trigger.
        int start = tail.Length > 0 ? 0 :
            Math.Max(0, (int)recording.Length - (LeadingFrames + initialVoiceFrames) * FrameBytes);
        int quietFrames = 0;
        for (int recorded = Math.Max(initialVoiceFrames, tail.Length / FrameBytes); recorded < MaxCommandFrames; recorded++)
        {
            await ReadFrameAsync(frame, cancellationToken);
            recording.Write(frame);
            quietFrames = GetLevel(frame) < voiceLevel ? quietFrames + 1 : 0;
            if (quietFrames == EndSilenceFrames)
                break;
        }

        if (quietFrames > SavedSilenceFrames)
            recording.SetLength(recording.Length - (quietFrames - SavedSilenceFrames) * FrameBytes);
        return recording.GetBuffer().AsSpan(start, (int)recording.Length - start).ToArray();
    }

    private static double GetVoiceThreshold(double ambientLevel) =>
        Math.Clamp(ambientLevel * 2, MinimumVoiceLevel, 0.025);

    public static double GetLevel(ReadOnlySpan<byte> frame)
    {
        double sumSquares = 0;
        for (int index = 0; index < frame.Length; index += sizeof(short))
        {
            double sample = BinaryPrimitives.ReadInt16LittleEndian(frame[index..]) / 32768.0;
            sumSquares += sample * sample;
        }
        return Math.Sqrt(sumSquares / (frame.Length / sizeof(short)));
    }

    public static void WriteWave(string path, byte[] pcm)
    {
        using var stream = File.Create(path);
        WriteWave(stream, pcm);
    }

    public static void WriteWave(Stream stream, byte[] pcm)
    {
        const short channels = 1;
        const short bitsPerSample = sizeof(short) * 8;
        const short blockAlign = channels * sizeof(short);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + pcm.Length);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write(channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * blockAlign);
        writer.Write(blockAlign);
        writer.Write(bitsPerSample);
        writer.Write("data"u8);
        writer.Write(pcm.Length);
        writer.Write(pcm);
    }

    public async ValueTask DisposeAsync()
    {
        windows?.Dispose();
        if (process == null) return;
        using (process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync();
        }
    }
}
