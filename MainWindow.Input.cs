using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace JarvisHUD;

public partial class MainWindow
{
    private enum InputKind { Text, ExplainSelection, Record, ToggleMicrophone, DiscardDraft }
    private readonly record struct InputAction(InputKind Kind, string? Text = null, Guid ChatId = default);
    private readonly Channel<InputAction> incoming = Channel.CreateBounded<InputAction>(8);
    private readonly CancellationTokenSource windowLifetime = new();
    private readonly DispatcherTimer timerClock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<DateTimeOffset> timers = [];
    private PosixSignalRegistration? recordSignal;
    private bool microphonePaused;
    private string? projectFolder;

    private void InitializeInput()
    {
        timerClock.Tick += (_, _) => UpdateTimers();
        InitializeShortcuts();
        if (OperatingSystem.IsWindows())
        {
            ExplainShortcutButton.IsVisible = ExplainShortcutLabel.IsVisible = false;
            ShowInTaskbar = false;
        }
        DraftText.AddHandler(KeyDownEvent, DraftKeyDown, RoutingStrategies.Tunnel);
        if (OperatingSystem.IsLinux())
        {
            // SIGUSR1 is 10 on the Linux x64/ARM deployments used by this launcher.
            recordSignal = PosixSignalRegistration.Create((PosixSignal)10, context =>
            {
                context.Cancel = true;
                Dispatcher.UIThread.Post(() => QueueInput(new(InputKind.Record)));
            });
            _ = Task.Run(() => ListenForSelectionsAsync(windowLifetime.Token));
        }
        if (Environment.GetCommandLineArgs().Contains("--record-on-start"))
            QueueInput(new(InputKind.Record));
        Closed += (_, _) =>
        {
            recordSignal?.Dispose();
            windowLifetime.Cancel();
            timerClock.Stop();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
        {
            if (pendingChatDeletion.HasValue)
                CancelChatDeletion(this, e);
            else if (ChatMenuOverlay.IsVisible)
            {
                HideChatMenu();
                DraftText.Focus();
            }
            else
                _ = HidePanelAsync();
            e.Handled = true;
        }
    }

    private void DraftKeyDown(object? sender, KeyEventArgs e)
    {
        if (shortcuts[ShortcutAction.NewLine].Matches(e))
        {
            string text = DraftText.Text ?? "";
            int start = Math.Min(DraftText.SelectionStart, DraftText.SelectionEnd);
            int length = Math.Abs(DraftText.SelectionEnd - DraftText.SelectionStart);
            if (text.Length - length < DraftText.MaxLength)
            {
                DraftText.SelectedText = "\n";
                DraftText.CaretIndex = start + 1;
            }
            e.Handled = true;
        }
        else if (shortcuts[ShortcutAction.Send].Matches(e))
        {
            SubmitDraft();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            // AcceptsReturn lets pasted messages contain newlines, while the hotkey controls typing them.
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (string.IsNullOrEmpty(DraftText.Text))
                _ = HidePanelAsync();
            else
            {
                DraftText.Clear();
                QueueInput(new(InputKind.DiscardDraft));
            }
            e.Handled = true;
        }
    }

    private void SubmitClicked(object? sender, RoutedEventArgs e) => SubmitDraft();
    private void RecordClicked(object? sender, RoutedEventArgs e) => QueueInput(new(InputKind.Record));
    private void PauseClicked(object? sender, RoutedEventArgs e) => QueueInput(new(InputKind.ToggleMicrophone));

    private void PromptClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string prompt } && string.IsNullOrWhiteSpace(DraftText.Text))
            DraftText.Text = prompt;
        DraftText.Focus();
        DraftText.CaretIndex = DraftText.Text?.Length ?? 0;
    }

    private void SubmitDraft()
    {
        string text = DraftText.Text?.Trim() ?? "";
        if (text.Length > 0 && QueueInput(new(InputKind.Text, text, activeChat.Id)))
            DraftText.Clear();
    }

    private bool QueueInput(InputAction action)
    {
        bool queued = incoming.Writer.TryWrite(action);
        if (!queued)
            SetStage(HudPhase.Error, "Слишком много запросов в очереди. Попробуйте чуть позже.");
        return queued;
    }

    private async Task<ChatRequest> ReadRequestAsync(WakeWordRecognizer? recognizer)
    {
        bool reviewing = false;
        CancellationToken shutdown = windowLifetime.Token;
        while (true)
        {
            shutdown.ThrowIfCancellationRequested();
            if (incoming.Reader.TryRead(out var action))
            {
                switch (action.Kind)
                {
                    case InputKind.Text:
                        return new(action.ChatId, action.Text!);
                    case InputKind.ExplainSelection:
                        return new(action.ChatId, action.Text!, ExplainSelection: true);
                    case InputKind.ToggleMicrophone:
                        microphonePaused = !microphonePaused;
                        bool paused = microphonePaused;
                        Dispatcher.UIThread.Post(() =>
                            PauseButton.Content = paused ? "Возобновить фон" : "Пауза микрофона");
                        continue;
                    case InputKind.DiscardDraft:
                        reviewing = false;
                        continue;
                }

                ChatRequest? dictated = await ReadVoiceWithControlsAsync(null, manual: true, shutdown);
                if (dictated is { } manual && !await ReviewTranscriptAsync(manual))
                    return manual;
                reviewing = dictated != null;
                continue;
            }

            if (reviewing || microphonePaused || recognizer == null)
            {
                if (!reviewing)
                    SetStage(HudPhase.Waiting, "Фоновое прослушивание выключено.");
                await incoming.Reader.WaitToReadAsync(shutdown);
                continue;
            }

            SetStage(HudPhase.Waiting);
            ChatRequest? spoken = await ReadVoiceWithControlsAsync(recognizer, manual: false, shutdown);
            if (spoken is { } voice && !await ReviewTranscriptAsync(voice))
                return voice;
            reviewing = spoken != null;
        }
    }

    private async Task<ChatRequest?> ReadVoiceWithControlsAsync(
        WakeWordRecognizer? recognizer, bool manual, CancellationToken shutdown)
    {
        using var cycle = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        Task<ChatRequest?> recording = CaptureVoiceAsync(recognizer, manual, cycle.Token);
        Task<bool> controls = incoming.Reader.WaitToReadAsync(cycle.Token).AsTask();

        if (await Task.WhenAny(recording, controls) == controls)
        {
            cycle.Cancel();
            try { await recording; }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException
                or UnauthorizedAccessException or Win32Exception)
            {
                Console.Error.WriteLine(ex.Message);
            }
            shutdown.ThrowIfCancellationRequested();
            return null;
        }

        try
        {
            ChatRequest? captured = await recording;
            if (captured is { } phrase && !string.IsNullOrWhiteSpace(phrase.Text))
                return phrase;
            SetStage(HudPhase.Error, "Речь не распознана. Можно ввести запрос с клавиатуры.");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException
            or UnauthorizedAccessException or Win32Exception)
        {
            SetStage(HudPhase.Error, ex.Message);
        }
        finally
        {
            await cycle.CancelAsync();
        }

        // Keep a device error visible, but permit typed input or another control immediately.
        using var hold = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        hold.CancelAfter(TimeSpan.FromSeconds(2));
        try { await incoming.Reader.WaitToReadAsync(hold.Token); }
        catch (OperationCanceledException) when (!shutdown.IsCancellationRequested) { }
        return null;
    }

    private async Task<ChatRequest?> CaptureVoiceAsync(WakeWordRecognizer? recognizer, bool manual, CancellationToken cancellationToken)
    {
        byte[]? audio;
        Guid chatId;
        await using (var microphone = new MicrophoneCapture())
        {
            double level = 0;
            if (!manual)
                level = await ListenForWakeWordAsync(microphone, recognizer!, cancellationToken);

            chatId = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ShowPanel();
                return activeChat.Id;
            });
            SetStage(HudPhase.Recording, "Говорите. Esc отменяет запись.");
            audio = await microphone.RecordCommandAsync(level, afterWakeWord: !manual, cancellationToken);
        }
        if (audio == null)
            return null;
        SetStage(HudPhase.Transcribing);
        string transcript = await LocalAi.TranscribeAsync(audio, cancellationToken);
        if (!manual)
            transcript = Regex.Replace(transcript, @"^джарвис\b[\s,.:;!?–—…-]*", "", RegexOptions.IgnoreCase);
        return new ChatRequest(chatId, transcript);
    }

    private async Task<bool> ReviewTranscriptAsync(ChatRequest request)
    {
        return await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ReviewSpeech.IsChecked != true)
                return false;
            ChatSession? chat = chats.Chats.Find(item => item.Id == request.ChatId);
            if (chat == null)
                return true;
            if (chat != activeChat)
            {
                if (string.IsNullOrWhiteSpace(chat.Draft))
                    chat.Draft = request.Text;
                SetStage(HudPhase.Waiting, $"Диктовка сохранена в чате «{chat.Title}».");
                return true;
            }
            if (!string.IsNullOrWhiteSpace(DraftText.Text))
            {
                SetStage(HudPhase.Waiting, "Введённый текст сохранён. Отправьте его или нажмите Esc.");
                return true;
            }
            DraftText.Text = request.Text;
            DraftText.Focus();
            DraftText.CaretIndex = request.Text.Length;
            SetStage(HudPhase.Waiting, $"Проверьте текст и нажмите {shortcuts[ShortcutAction.Send].Display}. Esc отменяет отправку.");
            return true;
        });
    }

    private async void ChooseFolderClicked(object? sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Выберите папку для поиска", AllowMultiple = false
            });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is string path)
            {
                projectFolder = path;
                FolderButton.Content = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name
                    ? $"Поиск: {name}" : "Папка выбрана";
                ToolTip.SetTip(FolderButton, path);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetStage(HudPhase.Error, $"Не удалось открыть папку: {ex.Message}");
        }
    }

    private void SourceClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AnswerSource source })
            return;
        bool https = Uri.TryCreate(source.Location, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
        if (https || Path.IsPathFullyQualified(source.Location) && File.Exists(source.Location))
            LaunchDesktopTool("xdg-open", new[] { source.Location });
    }

    private static void LaunchDesktopTool(string executable, IEnumerable<string> args)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (executable == "xdg-open") WindowsDesktop.OpenSource(args.First());
                else if (executable == "notify-send") WindowsDesktop.TimerElapsed();
                return;
            }
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            foreach (string arg in args)
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine(ex.Message);
        }
    }

    private async Task<string?> HandleDailyToolsAsync(string text, CancellationToken cancellationToken)
    {
        string? reply = DailyTools.ClockReply(text, DateTimeOffset.Now);
        if (reply != null)
            return reply;
        if (DailyTools.TryTimer(text, out var duration))
        {
            if (duration == default)
                return "Укажите длительность от одной секунды до суток, например «Поставь таймер на пять минут».";
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (timers.Count >= 10)
                    return "Сначала дождитесь окончания одного из десяти активных таймеров.";
                timers.Add(DateTimeOffset.UtcNow.Add(duration));
                UpdateTimers();
                timerClock.Start();
                return $"Таймер запущен на {FormatDuration(duration)}.";
            });
        }
        if (text is not ("отмени таймер" or "останови таймер"))
            return null;

        return await Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateTimers();
            if (timers.Count == 0)
                return "Активных таймеров нет.";
            timers.RemoveAt(timers.Count - 1);
            UpdateTimers();
            return "Последний таймер отменён.";
        });
    }

    private void UpdateTimers()
    {
        var now = DateTimeOffset.UtcNow;
        int expired = timers.RemoveAll(time => time <= now);
        if (expired > 0)
            LaunchDesktopTool("notify-send", new[] { "-a", "J.A.R.V.I.S.", "Таймер", "Время вышло." });

        if (timers.Count == 0)
        {
            if (expired > 0)
                TimerStatus.Text = "Время вышло";
            else if (TimerStatus.Text != "Время вышло")
                TimerStatus.Text = "";
            TimerStatus.IsVisible = !string.IsNullOrEmpty(TimerStatus.Text);
            timerClock.Stop();
            return;
        }

        var remaining = TimeSpan.FromSeconds(Math.Ceiling((timers.Min() - now).TotalSeconds));
        TimerStatus.IsVisible = true;
        TimerStatus.Text = timers.Count == 1 ? $"Таймер {FormatDuration(remaining)}" : $"Таймеры ({timers.Count}) · {FormatDuration(remaining)}";
    }

    private static string FormatDuration(TimeSpan duration) =>
        $"{(int)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
}
