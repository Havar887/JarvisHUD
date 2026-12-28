using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal static class LocalAi
{
    private const string PreferredWhisperModel = "ggml-small.bin";
    private static readonly string UserModels = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "jarvishud", "models");

    public static string? FindModel(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, ".local-ai", "models", name);
            if (File.Exists(path) || Directory.Exists(path))
                return path;
        }

        string userPath = Path.Combine(UserModels, name);
        return File.Exists(userPath) || Directory.Exists(userPath) ? userPath : null;
    }

    public static async Task<string> TranscribeAsync(byte[] pcm, CancellationToken cancellationToken = default)
    {
        string? executable = Environment.GetEnvironmentVariable("JARVISHUD_WHISPER_EXECUTABLE");
        if (string.IsNullOrWhiteSpace(executable))
        {
            string bundled = Path.Combine(AppContext.BaseDirectory, "whisper", "whisper-cli.exe");
            executable = OperatingSystem.IsWindows() && File.Exists(bundled) ? bundled : "whisper-cli";
        }
        string? model = Environment.GetEnvironmentVariable("JARVISHUD_WHISPER_MODEL");
        if (string.IsNullOrWhiteSpace(model))
            model = FindModel(PreferredWhisperModel) ?? FindModel("ggml-base.bin");

        if (!File.Exists(model))
            throw new FileNotFoundException("Модель Whisper не найдена. Укажите JARVISHUD_WHISPER_MODEL.", model);

        if (OperatingSystem.IsWindows())
        {
            using var wave = new MemoryStream(pcm.Length + 44);
            MicrophoneCapture.WriteWave(wave, pcm);
            // An explicit output basename keeps whisper-cli from suppressing stdout for stdin.
            return await RunAudioToolAsync(executable, TimeSpan.FromSeconds(45), cancellationToken,
                wave.GetBuffer(), "-m", model, "-l", "ru", "-np", "-nt", "-bs", "1", "-bo", "1",
                "-of", "output", "-f", "-");
        }

        var directory = Directory.CreateTempSubdirectory("jarvishud-");
        try
        {
            string basename = Path.Combine(directory.FullName, "query");
            MicrophoneCapture.WriteWave(basename + ".wav", pcm);
            await RunAudioToolAsync(executable, TimeSpan.FromSeconds(45), cancellationToken, null,
                "-m", model, "-l", "ru", "-np", "-otxt", "-of", basename, "-f", basename + ".wav");
            return (await File.ReadAllTextAsync(basename + ".txt", cancellationToken)).Trim();
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task<string> RunAudioToolAsync(string executable, TimeSpan timeout,
        CancellationToken cancellationToken, byte[]? wave, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardInput = wave != null,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        foreach (string argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Не удалось запустить {Path.GetFileName(executable)}.", ex);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        try
        {
            if (wave != null)
            {
                using var input = process.StandardInput.BaseStream;
                await input.WriteAsync(wave, deadline.Token);
            }
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            if (!process.HasExited)
                process.Kill();
            await process.WaitForExitAsync();
            await Task.WhenAll(outputTask, errorTask);
            cancellationToken.ThrowIfCancellationRequested();
            if (ex is IOException) throw;
            throw new TimeoutException($"{Path.GetFileName(executable)} не ответил вовремя.");
        }

        string result = await outputTask;
        string error = await errorTask;
        if (process.ExitCode != 0)
        {
            Console.Error.WriteLine(error);
            throw new InvalidOperationException($"Ошибка {Path.GetFileName(executable)} (код {process.ExitCode}).");
        }
        return result.Trim();
    }
}
