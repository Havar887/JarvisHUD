using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace JarvisHUD;

public partial class MainWindow
{
    private static readonly string VoiceSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "jarvishud", "voice");

    private void InitializeVoices()
    {
        ElevenLabsSetupButton.IsVisible = !ElevenLabsSpeech.UsesEnvironmentKey;
        if (ShowElevenLabsVoice())
            return;

        var voices = new List<SileroVoice>();
        if (speech.UsesBuiltInWorker)
        {
            string? v5 = LocalAi.FindModel("v5_6_ru.pt");
            string? v4 = LocalAi.FindModel("v4_ru.pt");
            if (v5 != null)
            {
                voices.Add(new("aidar-v5", "Айдар · v5.6", "aidar", v5));
                voices.Add(new("eugene-v5", "Евгений · v5.6", "eugene", v5));
            }
            if (v4 != null)
                voices.Add(new("aidar-v4", "Айдар · v4", "aidar", v4));

            string? model = Environment.GetEnvironmentVariable("JARVISHUD_SILERO_MODEL");
            string speaker = Environment.GetEnvironmentVariable("JARVISHUD_SILERO_SPEAKER") ?? "aidar";
            if (!string.IsNullOrWhiteSpace(model))
                voices.Insert(0, new("custom", "Голос из конфигурации", speaker, model));
        }

        VoicePicker.ItemsSource = voices.Select(voice => new ComboBoxItem
        {
            Content = voice.Label,
            Tag = voice
        }).ToArray();
        if (voices.Count == 0)
        {
            VoicePicker.PlaceholderText = speech.UsesWindowsVoice ? "Системный голос Windows" :
                speech.UsesBuiltInWorker ? "Нет моделей для выбора" : "Голос задан внешним скриптом";
            VoicePicker.IsEnabled = false;
            return;
        }

        int selected = -1;
        try
        {
            if (File.Exists(VoiceSettingsPath))
            {
                string saved = File.ReadAllText(VoiceSettingsPath).Trim();
                selected = voices.FindIndex(voice => voice.Id == saved);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Не удалось прочитать выбранный голос: {ex.Message}");
        }

        if (selected < 0 && Environment.GetEnvironmentVariable("JARVISHUD_SILERO_SPEAKER") is { } preferredSpeaker &&
            voices[0].Id != "custom")
            selected = voices.FindIndex(voice => voice.Speaker == preferredSpeaker);
        VoicePicker.SelectedIndex = selected >= 0 ? selected : 0;
        speech.SelectVoice((SileroVoice)((ComboBoxItem)VoicePicker.SelectedItem!).Tag!);
        VoicePicker.SelectionChanged += VoiceSelectionChanged;
    }

    private bool ShowElevenLabsVoice()
    {
        if (speech.ElevenLabsVoiceLabel is not { } label)
            return false;

        VoicePicker.SelectionChanged -= VoiceSelectionChanged;
        VoicePicker.ItemsSource = new[] { label };
        VoicePicker.SelectedIndex = 0;
        VoicePicker.IsEnabled = false;
        ElevenLabsSetupButton.Content = "Заменить ключ ElevenLabs…";
        return true;
    }

    private void ToggleElevenLabsSetup(object? sender, RoutedEventArgs e)
    {
        if (ElevenLabsSetup.IsVisible)
            VoiceSettingsClosed(sender, EventArgs.Empty);
        else
        {
            ElevenLabsSetup.IsVisible = true;
            ElevenLabsKey.Focus();
        }
    }

    private void VoiceSettingsClosed(object? sender, EventArgs e)
    {
        ElevenLabsSetup.IsVisible = false;
        ElevenLabsKey.Clear();
        ElevenLabsSetupStatus.IsVisible = false;
    }

    private async void ConnectElevenLabs(object? sender, RoutedEventArgs e)
    {
        string? key = ElevenLabsKey.Text?.Trim();
        ElevenLabsSetupStatus.IsVisible = true;
        if (string.IsNullOrWhiteSpace(key) || key.AsSpan().ContainsAny('\r', '\n'))
        {
            ElevenLabsSetupStatus.Text = "Вставьте API-ключ из ElevenLabs.";
            return;
        }

        ElevenLabsSetupButton.IsEnabled = ElevenLabsConnectButton.IsEnabled = ElevenLabsKey.IsEnabled = false;
        ElevenLabsSetupStatus.Text = "Проверяю доступ к озвучке…";
        try
        {
            await speech.EnableElevenLabsAsync(key, windowLifetime.Token);
            ShowElevenLabsVoice();
            VoiceSettingsClosed(sender, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HttpRequestException)
        {
            ElevenLabsSetupStatus.Text = ex is HttpRequestException
                ? "Не удалось связаться с ElevenLabs. Попробуйте ещё раз."
                : ex.Message;
            ElevenLabsSetupStatus.IsVisible = true;
        }
        catch (OperationCanceledException) when (windowLifetime.IsCancellationRequested) { }
        finally
        {
            ElevenLabsSetupButton.IsEnabled = ElevenLabsConnectButton.IsEnabled = ElevenLabsKey.IsEnabled = true;
        }
    }

    private async void VoiceSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (VoicePicker.SelectedItem is not ComboBoxItem { Tag: SileroVoice voice })
            return;

        speech.SelectVoice(voice);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(VoiceSettingsPath)!);
            File.WriteAllText(VoiceSettingsPath, voice.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStage(HudPhase.Error, "Не удалось сохранить выбранный голос.");
            Console.Error.WriteLine(ex.Message);
        }

        try { await Task.Run(() => speech.WarmUpAsync(windowLifetime.Token)); }
        catch (OperationCanceledException) when (windowLifetime.IsCancellationRequested) { }
    }
}
