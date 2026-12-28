using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace JarvisHUD;

internal static class WindowsDesktop
{
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    public static void TimerElapsed() => MessageBeep(0x40);

    internal static string? Target(VoiceApplication app) => app switch
    {
        VoiceApplication.YouTube => "https://www.youtube.com/",
        VoiceApplication.Browser => "https://www.google.com/",
        VoiceApplication.Telegram => "https://web.telegram.org/",
        VoiceApplication.Terminal => Path.Combine(Environment.SystemDirectory, "cmd.exe"),
        VoiceApplication.Settings => "ms-settings:",
        VoiceApplication.Music => "https://music.yandex.ru/",
        VoiceApplication.Vesktop => "https://discord.com/app",
        VoiceApplication.Modrinth => "https://modrinth.com/",
        VoiceApplication.Steam => "steam://open/main",
        _ => null
    };

    public static string Execute(VoiceCommand command)
    {
        if (command.Action == VoiceAction.CloseApplication)
            return "Закройте окно вручную, чтобы не потерять несохранённые данные.";
        if (command.Action != VoiceAction.OpenApplication || Target(command.Application) is not { } target)
            return "Команда не поддерживается.";
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return "Выполняю, сэр.";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return "Не удалось открыть приложение. Проверьте, установлено ли оно.";
        }
    }

    public static void OpenSource(string location)
    {
        if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            using var browser = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        else if (Path.IsPathFullyQualified(location) && File.Exists(location))
        {
            // Search results may include scripts. Always open local files as text.
            var editor = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            using var file = Process.Start(new ProcessStartInfo(editor) { UseShellExecute = false, ArgumentList = { location } });
        }
    }
}
