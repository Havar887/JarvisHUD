using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace JarvisHUD;

internal sealed record SileroVoice(string Id, string Label, string Speaker, string Model);

internal sealed class SpeechOutput(string python, string? legacyScript, string legacyWave) : IAsyncDisposable
{
    private static readonly TimeSpan StartupLimit = TimeSpan.FromSeconds(OperatingSystem.IsWindows() ? 45 : 15);
    private static readonly TimeSpan SynthesisLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PlaybackLimit = TimeSpan.FromSeconds(60);
    private static readonly Regex SentenceBoundary = new(@"(?<=[.!?…])\s+(?=[\p{Lu}\p{Nd}])");
    private ElevenLabsSpeech? elevenLabs = ElevenLabsSpeech.FromConfiguration();
    private readonly SemaphoreSlim synthGate = new(1);
    private Process? synth;
    private DirectoryInfo? audioDirectory;
    private DateTimeOffset retryAfter;
    private SileroVoice? selectedVoice;
    private SileroVoice? loadedVoice;
    private bool disposed;

    public bool UsesWindowsVoice => OperatingSystem.IsWindows() && legacyScript == null &&
        Volatile.Read(ref selectedVoice) == null && Volatile.Read(ref elevenLabs) == null;

    public bool UsesBuiltInWorker => legacyScript == null;
    public string? ElevenLabsVoiceLabel => Volatile.Read(ref elevenLabs)?.VoiceLabel;

    public void SelectVoice(SileroVoice voice) => Volatile.Write(ref selectedVoice, voice);

    public async Task EnableElevenLabsAsync(string apiKey, CancellationToken cancellationToken)
    {
        var provider = ElevenLabsSpeech.FromKey(apiKey);
        using (await provider.OpenAudioAsync("Здравствуйте, сэр.", cancellationToken).ConfigureAwait(false)) { }

        cancellationToken.ThrowIfCancellationRequested();
        try { provider.SaveKey(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("Не удалось сохранить ключ ElevenLabs.", ex);
        }
        Volatile.Write(ref elevenLabs, provider);
        await synthGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { ResetSynth(); }
        finally { synthGate.Release(); }
    }

    public async Task WarmUpAsync(CancellationToken cancellationToken)
    {
        await synthGate.WaitAsync(cancellationToken);
        try
        {
            if (!disposed && !UsesWindowsVoice && Volatile.Read(ref elevenLabs) == null)
                await EnsureSynthAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ResetSynth();
            throw;
        }
        catch (Exception ex) when (IsAudioError(ex))
        {
            HandleSynthError(ex);
        }
        finally
        {
            synthGate.Release();
        }
    }

    public async Task SpeakAsync(string text, Task startPlayback, CancellationToken cancellationToken)
    {
        string spokenText = RussianSpeechText.Normalize(text);
        if (string.IsNullOrWhiteSpace(spokenText))
            return;
        if (Volatile.Read(ref elevenLabs) is { } provider)
        {
            try
            {
                using var response = await provider.OpenAudioAsync(spokenText, cancellationToken);
                await startPlayback.WaitAsync(cancellationToken);
                await using var audioStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                await PlayAsync("-", (input, token) => audioStream.CopyToAsync(input, token), cancellationToken);
            }
            catch (Exception ex) when (IsAudioError(ex) || ex is HttpRequestException)
            {
                Console.Error.WriteLine($"Не удалось озвучить ответ через ElevenLabs: {ex.Message}");
            }
            return;
        }

        if (OperatingSystem.IsWindows() && UsesWindowsVoice)
        {
            await startPlayback.WaitAsync(cancellationToken);
            if (Environment.GetEnvironmentVariable("JARVISHUD_WINDOWS_VOICE") != "0")
                await WindowsVoice.SpeakAsync(spokenText, cancellationToken);
            return;
        }

        using var speechLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = speechLifetime.Token;
        var audio = Channel.CreateBounded<byte[]>(2);
        Task synthesis = ProduceAudioAsync(SplitForSpeech(spokenText), audio.Writer, token);
        try
        {
            if (!await audio.Reader.WaitToReadAsync(token))
                return;
            await startPlayback.WaitAsync(token);
            if (legacyScript != null)
                await PlayAsync(legacyWave, null, token);
            else
                await PlayAsync("-", async (input, playbackToken) =>
                {
                    await foreach (var chunk in audio.Reader.ReadAllAsync(playbackToken))
                        await input.WriteAsync(chunk, playbackToken);
                }, token, rawPcm: true);
        }
        catch (Exception ex) when (IsAudioError(ex))
        {
            Console.Error.WriteLine($"Не удалось воспроизвести ответ: {ex.Message}");
        }
        finally
        {
            await speechLifetime.CancelAsync();
            try { await synthesis; }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }
    }

    private IEnumerable<string> SplitForSpeech(string text)
    {
        if (legacyScript != null || text.Length <= 125)
        {
            yield return text;
            yield break;
        }

        // Keep punctuation with each sentence so Silero can preserve questions and pauses.
        foreach (string sentence in SentenceBoundary.Split(text))
            if (!string.IsNullOrWhiteSpace(sentence))
                yield return sentence;
    }

    private async Task ProduceAudioAsync(IEnumerable<string> phrases, ChannelWriter<byte[]> output,
        CancellationToken cancellationToken)
    {
        // Keep access to the synth protocol serial, even while its audio plays in another task.
        try
        {
            await synthGate.WaitAsync(cancellationToken);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (disposed || Volatile.Read(ref elevenLabs) != null || !await EnsureSynthAsync(cancellationToken))
                    return;
                foreach (string phrase in phrases)
                {
                    if (string.IsNullOrWhiteSpace(phrase))
                        continue;
                    cancellationToken.ThrowIfCancellationRequested();
                    var audio = await SynthesizeAsync(phrase, cancellationToken);
                    await output.WriteAsync(audio, cancellationToken);
                }
            }
            catch (Exception ex) when (IsAudioError(ex))
            {
                HandleSynthError(ex);
            }
            finally
            {
                synthGate.Release();
            }
        }
        finally
        {
            output.TryComplete();
        }
    }

    private async Task<bool> EnsureSynthAsync(CancellationToken cancellationToken)
    {
        var voice = Volatile.Read(ref selectedVoice);
        if (voice != loadedVoice)
        {
            ResetSynth();
            loadedVoice = voice;
            retryAfter = default;
        }
        if (DateTimeOffset.UtcNow < retryAfter)
            return false;
        if (synth is { HasExited: false })
            return true;

        ResetSynth();
        string script = legacyScript ?? Path.Combine(AppContext.BaseDirectory, "silero_worker.py");
        var start = new ProcessStartInfo(python)
        {
            ArgumentList = { script },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        if (legacyScript == null)
        {
            audioDirectory = Directory.CreateTempSubdirectory("jarvishud-voice-");
            start.ArgumentList.Add(RawAudioPath);
            if (voice != null)
            {
                start.Environment["JARVISHUD_SILERO_MODEL"] = voice.Model;
                start.Environment["JARVISHUD_SILERO_SPEAKER"] = voice.Speaker;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            start.StandardInputEncoding = new System.Text.UTF8Encoding(false);
            start.StandardOutputEncoding = System.Text.Encoding.UTF8;
        }
        synth = Process.Start(start) ?? throw new IOException("Не удалось запустить Silero.");
        try
        {
            string? greeting = await synth.StandardOutput.ReadLineAsync(cancellationToken)
                .AsTask().WaitAsync(StartupLimit, cancellationToken);
            if (greeting != "READY")
                throw new IOException("Silero не вышла на готовность.");
            return true;
        }
        catch (OperationCanceledException)
        {
            ResetSynth();
            throw;
        }
    }

    private string RawAudioPath => Path.Combine(audioDirectory!.FullName, "reply.pcm");

    private async Task<byte[]> SynthesizeAsync(string phrase, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(SynthesisLimit);
        // Give a nearly finished phrase time to complete and keep the model warm.
        using var interrupted = cancellationToken.Register(() => deadline.CancelAfter(TimeSpan.FromMilliseconds(400)));
        try
        {
            // The worker expects one line and emits one DONE per request.
            string line = phrase.ReplaceLineEndings(" ");
            await synth!.StandardInput.WriteLineAsync(line.AsMemory(), deadline.Token);
            await synth.StandardInput.FlushAsync(deadline.Token);
            string? status = await synth.StandardOutput.ReadLineAsync(deadline.Token);
            if (status != "DONE")
                throw new IOException("Silero не подготовила аудио ответа.");
            if (legacyScript != null)
                return File.Exists(legacyWave) ? [] : throw new IOException("Silero не сохранила звуковой файл.");

            byte[] data = await File.ReadAllBytesAsync(RawAudioPath, deadline.Token);
            return data.Length > 0 && data.Length % 2 == 0
                ? data
                : throw new IOException("Silero вернула некорректные аудиоданные.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ResetSynth();
            throw;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Silero не подготовила звук вовремя.");
        }
    }

    private static async Task PlayAsync(string file, Func<Stream, CancellationToken, Task>? writeAudio,
        CancellationToken cancellationToken, bool rawPcm = false)
    {
        var start = new ProcessStartInfo("mpv")
        {
            ArgumentList = { "--no-terminal", "--no-video" },
            UseShellExecute = false,
            RedirectStandardInput = writeAudio != null,
            CreateNoWindow = true
        };
        if (rawPcm)
        {
            start.ArgumentList.Add("--demuxer=rawaudio");
            start.ArgumentList.Add("--demuxer-rawaudio-rate=24000");
            start.ArgumentList.Add("--demuxer-rawaudio-channels=mono");
            start.ArgumentList.Add("--demuxer-rawaudio-format=s16le");
            start.ArgumentList.Add("--audio-buffer=0.1");
            start.ArgumentList.Add("--cache=no");
        }
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(file);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(PlaybackLimit);
        using var player = Process.Start(start) ?? throw new IOException("Не удалось запустить mpv.");
        try
        {
            if (writeAudio != null)
            {
                await using var input = player.StandardInput.BaseStream;
                await writeAudio(input, deadline.Token);
            }
            await player.WaitForExitAsync(deadline.Token);
            if (player.ExitCode != 0)
                throw new IOException($"Проигрыватель завершился с кодом {player.ExitCode}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Истекло время воспроизведения.");
        }
        finally
        {
            Stop(player);
        }
    }

    private static bool IsAudioError(Exception ex) =>
        ex is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException or TimeoutException;

    private void HandleSynthError(Exception ex)
    {
        ResetSynth();
        retryAfter = DateTimeOffset.UtcNow.AddSeconds(20);
        Console.Error.WriteLine($"Озвучивание временно недоступно: {ex.Message}");
    }

    public async ValueTask DisposeAsync()
    {
        await synthGate.WaitAsync();
        try
        {
            disposed = true;
            ResetSynth();
        }
        finally
        {
            synthGate.Release();
        }
    }

    private void ResetSynth()
    {
        if (synth is { } process)
        {
            synth = null;
            using (process)
                Stop(process);
        }
        if (audioDirectory is { } directory)
        {
            audioDirectory = null;
            try { directory.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Не удалось удалить временное аудио: {ex.Message}");
            }
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(500);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or AggregateException)
        {
            Console.Error.WriteLine($"Не удалось остановить аудиопроцесс: {ex.Message}");
        }
    }
}
