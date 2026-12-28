using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal static class WindowsOllama
{
    public static async Task StartIfNeededAsync()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        var project = folder.Parent?.Parent;
        if (folder.Parent?.Name != "bin" || project == null ||
            !File.Exists(Path.Combine(project.FullName, "JarvisHUD.csproj"))) return;
        string root = Path.Combine(project.FullName, ".local-ai");
        string executable = Path.Combine(root, "ollama", "ollama.exe");
        if (!File.Exists(executable)) return;

        using var probe = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await probe.ConnectAsync("127.0.0.1", 11434, timeout.Token);
            return;
        }
        catch (OperationCanceledException) { return; }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { }
        catch (SocketException) { return; }

        var start = new ProcessStartInfo(executable, "serve")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root
        };
        start.Environment["OLLAMA_HOST"] = "127.0.0.1:11434";
        start.Environment["OLLAMA_NO_CLOUD"] = "1";
        start.Environment["OLLAMA_MODELS"] = Path.Combine(root, "ollama-models");
        try { using var server = Process.Start(start); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine($"Не удалось запустить Ollama: {ex.Message}");
        }
    }
}
