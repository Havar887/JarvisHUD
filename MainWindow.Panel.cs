using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace JarvisHUD;

public partial class MainWindow
{
    private PosixSignalRegistration? panelSignal;
    private int panelRevision;
    private bool panelOpen;

    private void InitializePanel(EventWaitHandle? signal)
    {
        Opened += (_, _) => ShowPanel();
        if (signal != null)
        {
            var registration = ThreadPool.RegisterWaitForSingleObject(signal,
                (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (!isRealExit) ShowPanel();
                }), null, Timeout.Infinite, false);
            Closed += (_, _) =>
            {
                registration.Unregister(null);
                signal.Dispose();
            };
        }
        else if (OperatingSystem.IsLinux())
        {
            panelSignal = PosixSignalRegistration.Create((PosixSignal)12, context =>
            {
                context.Cancel = true;
                Dispatcher.UIThread.Post(TogglePanel);
            });
        }
        Closed += (_, _) => panelSignal?.Dispose();
    }

    internal void TogglePanel()
    {
        if (panelOpen)
            _ = HidePanelAsync();
        else
            ShowPanel();
    }

    internal void RequestPanelExit()
    {
        isRealExit = true;
        Close();
    }

    private void ShowPanel()
    {
        panelOpen = true;
        int revision = ++panelRevision;
        if (!IsVisible || !PanelSurface.Classes.Contains("open"))
            PlacePanel();
        if (!IsVisible)
            Show();
        Activate();
        PanelSurface.IsHitTestVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (revision == panelRevision)
                PanelSurface.Classes.Add("open");
        }, DispatcherPriority.Background);
    }

    private void PlacePanel()
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen == null)
            return;
        double scale = screen.Scaling;
        var area = screen.WorkingArea;
        int margin = (int)Math.Round(12 * scale);
        bool gnome = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?
            .Contains("GNOME", StringComparison.OrdinalIgnoreCase) == true;
        int top = gnome ? Math.Max(area.Y, screen.Bounds.Y + (int)Math.Round(32 * scale)) : area.Y;
        double availableHeight = (area.Bottom - top - 2 * margin) / scale;
        double availableWidth = (area.Width - 2 * margin) / scale;
        Width = Math.Max(1, Math.Min(405, Math.Min(availableWidth, availableHeight * 9.0 / 16)));
        Height = Width * 16.0 / 9;
        int y = OperatingSystem.IsWindows()
            ? area.Bottom - margin - (int)Math.Round(Height * scale)
            : top + margin;
        Position = new PixelPoint(area.Right - margin - (int)Math.Round(Width * scale), y);
    }

    private async Task HidePanelAsync()
    {
        HideChatMenu();
        HideShortcuts();
        HideModelSettings();
        ModelIconButton.Flyout?.Hide();
        SettingsButton.Flyout?.Hide();
        panelOpen = false;
        int revision = ++panelRevision;
        PanelSurface.IsHitTestVisible = false;
        PanelSurface.Classes.Remove("open");
        await Task.Delay(320);
        if (revision == panelRevision)
            Hide();
    }

    private async void HidePanelClicked(object? sender, RoutedEventArgs e) => await HidePanelAsync();
}
