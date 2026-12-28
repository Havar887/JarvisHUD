using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal static class LinuxDesktop
{
    public static async Task<string> ExecuteAsync(VoiceCommand command, CancellationToken cancellationToken)
    {
        bool closing = command.Action == VoiceAction.CloseApplication;
        if (closing && command.Application == VoiceApplication.YouTube)
            return "Вкладку YouTube можно закрыть в браузере, сэр.";

        (string Executable, string[] Arguments, string ProcessName) target = command.Application switch
        {
            VoiceApplication.YouTube => ("zen-browser", ["https://youtube.com"], "zen"),
            VoiceApplication.Browser => ("zen-browser", [], "zen"),
            VoiceApplication.Telegram => ("Telegram", [], "telegram"),
            VoiceApplication.Terminal => ("kitty", [], "kitty"),
            VoiceApplication.Settings => ("gnome-control-center", [], "gnome-control-c"),
            VoiceApplication.Music => ("gtk-launch", ["yandexmusic"], "yandexmusic"),
            VoiceApplication.Vesktop => ("flatpak", ["run", "dev.vencord.Vesktop"], "dev.vencord.Vesktop"),
            VoiceApplication.Modrinth => ("flatpak", ["run", "com.modrinth.ModrinthApp"], "com.modrinth.ModrinthApp"),
            VoiceApplication.Steam => ("steam", [], "steam"),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };

        var (executable, arguments, processName) = target;
        if (closing)
        {
            if (executable == "flatpak")
                arguments = ["kill", processName];
            else
            {
                executable = "pkill";
                arguments = ["-TERM", "-i", "-x", processName];
            }
        }

        try
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in arguments)
                start.ArgumentList.Add(argument);

            cancellationToken.ThrowIfCancellationRequested();
            using var process = Process.Start(start);
            if (process == null)
                return "Не удалось выполнить команду, сэр.";

            if (closing)
            {
                await process.WaitForExitAsync(cancellationToken);
                if (process.ExitCode != 0)
                    return "Не удалось закрыть приложение. Возможно, оно уже закрыто.";
            }

            return "Выполняю, сэр.";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine($"Ошибка команды приложения: {ex.Message}");
            return "Не удалось выполнить команду, сэр.";
        }
    }
}
