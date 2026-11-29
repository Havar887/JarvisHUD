using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace JarvisHUD;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?
                    .Contains("GNOME", StringComparison.OrdinalIgnoreCase) != true)
            {
                var tray = new TrayIcon { Icon = window.Icon, ToolTipText = "JarvisHUD" };
                var toggle = new NativeMenuItem("Открыть или свернуть");
                var quit = new NativeMenuItem("Выйти");
                tray.Menu = new NativeMenu { Items = { toggle, quit } };
                tray.Clicked += (_, _) => Dispatcher.UIThread.Post(window.TogglePanel);
                toggle.Click += (_, _) => Dispatcher.UIThread.Post(window.TogglePanel);
                quit.Click += (_, _) => Dispatcher.UIThread.Post(window.RequestPanelExit);
                TrayIcon.SetIcons(this, new TrayIcons { tray });
                desktop.Exit += (_, _) => tray.Dispose();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
