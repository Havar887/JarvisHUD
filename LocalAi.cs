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

    public static async Task<string> TranscribeAsync(string audioPath, CancellationToken cancellationToken = default)
    {
        string executable = Environment.GetEnvironmentVariable("JARVISHUD_WHISPER_EXECUTABLE")
                            ?? "whisper-cli";
        string? model = Environment.GetEnvironmentVariable("JARVISHUD_WHISPER_MODEL");
        if (string.IsNullOrWhiteSpace(model))
            model = FindModel(PreferredWhisperModel) ?? FindModel("ggml-base.bin");

        if (!File.Exists(model))
            throw new FileNotFoundException("Модель Whisper не найдена. Укажите JARVISHUD_WHISPER_MODEL.", model);

        string transcriptBase = Path.ChangeExtension(audioPath, null);
        await RunAudioToolAsync(executable, TimeSpan.FromSeconds(45), cancellationToken,
            "-m", model, "-l", "ru", "-np", "-otxt", "-of", transcriptBase,
            "-f", audioPath);

        return (await File.ReadAllTextAsync(transcriptBase + ".txt", cancellationToken)).Trim();
    }

    private static async Task RunAudioToolAsync(string executable, TimeSpan timeout,
        CancellationToken cancellationToken, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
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
        var outputTask = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var errorTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            await outputTask;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill();
            await process.WaitForExitAsync();
            await Task.WhenAll(outputTask, errorTask);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(executable)} не ответил вовремя.");
        }

        string error = await errorTask;
        if (process.ExitCode != 0)
        {
            Console.Error.WriteLine(error);
            throw new InvalidOperationException($"Ошибка {Path.GetFileName(executable)} (код {process.ExitCode}).");
        }
    }
}
