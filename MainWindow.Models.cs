using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace JarvisHUD;

public partial class MainWindow
{
    private ChatModelSettings modelSettings = null!;
    private ChatModelProfile activeModel = ChatModelProfile.DefaultOllama;
    private ChatModelProfile? editingModel;
    private CancellationTokenSource? modelCheck;
    private Bitmap? modelIcon;
    private bool updatingModelEditor;

    private void InitializeModels()
    {
        modelSettings = ChatModelSettings.Load();
        SetActiveModel(modelSettings.Active);
        Closed += (_, _) =>
        {
            modelCheck?.Cancel();
            ActiveModelIcon.Source = null;
            modelIcon?.Dispose();
        };
    }

    private void SetActiveModel(ChatModelProfile profile)
    {
        Volatile.Write(ref activeModel, profile);
        var uri = new Uri($"avares://JarvisHUD/Assets/Models/{profile.Icon}.png");
        Bitmap? newIcon = null;
        if (AssetLoader.Exists(uri))
        {
            using var stream = AssetLoader.Open(uri);
            newIcon = new Bitmap(stream);
        }
        ActiveModelIcon.Source = newIcon;
        ActiveModelIcon.IsVisible = newIcon != null;
        GenericModelIcon.IsVisible = newIcon == null;
        modelIcon?.Dispose();
        modelIcon = newIcon;
        ToolTip.SetTip(ModelIconButton, profile.Label);
        AutomationProperties.SetName(ModelIconButton, $"Модели. Активная модель: {profile.Label}");
    }

    private void OpenModelSettings(object? sender, RoutedEventArgs e)
    {
        if (ModelOverlay.IsVisible)
            return;
        SettingsButton.Flyout?.Hide();
        HideChatMenu();
        HideShortcuts();
        ModelOverlay.IsVisible = true;
        ModelPopup.Classes.Add("open");

        // Offer Gemini first while keeping the current Ollama configuration available in the list.
        ChatModelProfile? initial = modelSettings.Profiles.Length == 1 && modelSettings.Active.Id == Guid.Empty
            ? null
            : modelSettings.Active;
        updatingModelEditor = true;
        var entries = modelSettings.Profiles.Select(profile => new ComboBoxItem
        {
            Content = profile.Label,
            Tag = profile
        }).ToArray();
        SavedModelPicker.ItemsSource = entries;
        SavedModelPicker.SelectedItem = entries.FirstOrDefault(item => ((ChatModelProfile)item.Tag!).Id == initial?.Id);
        updatingModelEditor = false;
        EditModel(initial);
        ModelNameInput.Focus();
    }

    private void CloseModelSettings(object? sender, RoutedEventArgs e) => HideModelSettings();

    private void ModelBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        HideModelSettings();
        e.Handled = true;
    }

    private void HideModelSettings()
    {
        if (!ModelOverlay.IsVisible)
            return;
        ModelOverlay.IsVisible = false;
        ModelPopup.Classes.Remove("open");
        var pending = modelCheck;
        modelCheck = null;
        pending?.Cancel();
        ModelEditor.IsEnabled = true;
        ModelKeyInput.Clear();
        DraftText.Focus();
    }

    private void AddModelClicked(object? sender, RoutedEventArgs e)
    {
        updatingModelEditor = true;
        SavedModelPicker.SelectedItem = null;
        updatingModelEditor = false;
        EditModel(null);
        ModelProviderPicker.Focus();
    }

    private void SavedModelChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!updatingModelEditor && SavedModelPicker.SelectedItem is ComboBoxItem { Tag: ChatModelProfile profile })
            EditModel(profile);
    }

    private void EditModel(ChatModelProfile? profile)
    {
        editingModel = profile;
        updatingModelEditor = true;
        var provider = profile?.Provider ?? (modelSettings.Profiles.Any(saved => saved.Provider == ChatModelProvider.Gemini)
            ? ChatModelProvider.Compatible : ChatModelProvider.Gemini);
        ModelProviderPicker.SelectedIndex = (int)provider;
        ModelProviderPicker.IsEnabled = profile == null;
        ModelNameInput.Text = profile?.Model ?? DefaultModelName(provider);
        ModelAddressInput.Text = profile?.BaseUrl ?? "";
        ModelKeyInput.Clear();
        ModelSetupStatus.IsVisible = false;
        RefreshModelFields(provider);
        updatingModelEditor = false;
    }

    private void ModelProviderChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (updatingModelEditor || ModelProviderPicker.SelectedIndex < 0)
            return;
        var provider = (ChatModelProvider)ModelProviderPicker.SelectedIndex;
        ModelNameInput.Text = DefaultModelName(provider);
        ModelAddressInput.Clear();
        ModelKeyInput.Clear();
        ModelSetupStatus.IsVisible = false;
        RefreshModelFields(provider);
    }

    private static string DefaultModelName(ChatModelProvider provider) => provider switch
    {
        ChatModelProvider.Gemini => ChatModelProfile.DefaultGeminiModel,
        ChatModelProvider.Ollama => ChatModelProfile.DefaultOllama.Model,
        _ => ""
    };

    private void ModelAddressChanged(object? sender, TextChangedEventArgs e)
    {
        if (!updatingModelEditor && ModelProviderPicker.SelectedIndex == (int)ChatModelProvider.Compatible)
            RefreshModelFields(ChatModelProvider.Compatible);
    }

    private void RefreshModelFields(ChatModelProvider provider)
    {
        bool compatible = provider == ChatModelProvider.Compatible;
        ModelAddressFields.IsVisible = compatible;
        ModelKeyFields.IsVisible = provider != ChatModelProvider.Ollama;
        GeminiKeyLink.IsVisible = provider == ChatModelProvider.Gemini;
        var preview = new ChatModelProfile(Guid.Empty, provider, "", ModelAddressInput.Text?.Trim());
        ModelCloudHint.IsVisible = provider != ChatModelProvider.Ollama && preview.Endpoint?.IsLoopback != true;
        const string dataHint = "Сервер получает запрос и до четырёх последних пар сообщений. При объяснении или поиске он также может получить выбранный текст и найденные фрагменты.";
        ModelCloudHint.Text = preview.Endpoint is { Scheme: "http", IsLoopback: false }
            ? "HTTP передаёт данные без шифрования. " + dataHint
            : dataHint;
        ModelKeyInput.PlaceholderText = CanReuseModelKey(preview)
            ? "Сохранённый ключ"
            : compatible ? "При необходимости" : "Вставьте API-ключ";
    }

    private bool CanReuseModelKey(ChatModelProfile profile) =>
        editingModel is { ApiKey: { Length: > 0 } } saved && saved.Provider == profile.Provider && saved.Endpoint == profile.Endpoint;

    private async void ActivateModelClicked(object? sender, RoutedEventArgs e)
    {
        if (modelCheck != null || ModelProviderPicker.SelectedIndex < 0)
            return;
        var provider = (ChatModelProvider)ModelProviderPicker.SelectedIndex;
        var profile = new ChatModelProfile(editingModel?.Id ?? Guid.NewGuid(), provider, ModelNameInput.Text?.Trim() ?? "",
            provider == ChatModelProvider.Compatible ? ModelAddressInput.Text?.Trim() : null);
        string? key = provider == ChatModelProvider.Ollama ? null : ModelKeyInput.Text?.Trim();
        if (string.IsNullOrEmpty(key) && CanReuseModelKey(profile))
            key = editingModel!.ApiKey;
        profile = profile with { ApiKey = string.IsNullOrEmpty(key) ? null : key };

        ModelSetupStatus.IsVisible = true;
        if (!profile.IsUsable)
        {
            ModelSetupStatus.Text = string.IsNullOrWhiteSpace(profile.Model) ? "Введите имя модели."
                : profile.Endpoint == null ? "Укажите URL API, начиная с http:// или https://."
                : profile.Endpoint is { Scheme: "http", IsLoopback: false }
                    ? "Для передачи API-ключа укажите HTTPS-адрес."
                    : "Проверьте API-ключ.";
            return;
        }

        using var check = CancellationTokenSource.CreateLinkedTokenSource(windowLifetime.Token);
        modelCheck = check;
        check.CancelAfter(TimeSpan.FromSeconds(30));
        ModelEditor.IsEnabled = false;
        ModelSetupStatus.Text = "Проверяю подключение…";
        try
        {
            await ChatModels.GetReplyAsync(profile, "Ответь кратко.", "Ответь одним словом: готов.", [], check.Token);
            check.Token.ThrowIfCancellationRequested();
            var profiles = modelSettings.Profiles.Select(saved => saved.Id == profile.Id ? profile : saved).ToList();
            if (editingModel == null)
                profiles.Add(profile);
            var updated = new ChatModelSettings(profile.Id, profiles.ToArray());
            updated.Save();
            modelSettings = updated;
            SetActiveModel(profile);
            modelCheck = null;
            HideModelSettings();
        }
        catch (OperationCanceledException)
        {
            if (modelCheck == check && !windowLifetime.IsCancellationRequested)
                ModelSetupStatus.Text = "Сервер модели не ответил за 30 секунд.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                   HttpRequestException or InvalidOperationException)
        {
            if (modelCheck == check)
                ModelSetupStatus.Text = ex switch
                {
                    HttpRequestException => "Не удалось подключиться к серверу модели.",
                    JsonException => "Сервер модели вернул ответ неизвестного формата.",
                    IOException or UnauthorizedAccessException => "Не удалось сохранить настройки модели.",
                    _ => ex.Message
                };
        }
        finally
        {
            if (modelCheck == check)
            {
                modelCheck = null;
                ModelEditor.IsEnabled = true;
            }
        }
    }
}
