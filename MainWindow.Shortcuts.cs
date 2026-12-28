using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace JarvisHUD;

public partial class MainWindow
{
    private enum ShortcutAction { Record, Send, NewLine, Explain }

    private readonly record struct Shortcut(Key Key, KeyModifiers Modifiers = KeyModifiers.None)
    {
        [JsonIgnore]
        public string Display => (Modifiers.HasFlag(KeyModifiers.Meta) ? "Super+" : "") +
            Format("Ctrl+", "Alt+", "Shift+") + KeyName;
        public string Accelerator => Format("<Control>", "<Alt>", "<Shift>") +
            (Modifiers.HasFlag(KeyModifiers.Meta) ? "<Super>" : "") + KeyName.ToLowerInvariant();

        private string KeyName => Key switch
        {
            Key.Enter => "Enter",
            >= Key.D0 and <= Key.D9 => Key.ToString()[1..],
            _ => Key.ToString()
        };

        private string Format(string ctrl, string alt, string shift) =>
            (Modifiers.HasFlag(KeyModifiers.Control) ? ctrl : "") +
            (Modifiers.HasFlag(KeyModifiers.Alt) ? alt : "") +
            (Modifiers.HasFlag(KeyModifiers.Shift) ? shift : "");

        public bool Matches(KeyEventArgs e) => e.Key == Key && e.KeyModifiers == Modifiers;
    }

    private static readonly Dictionary<ShortcutAction, Shortcut> DefaultShortcuts = new()
    {
        [ShortcutAction.Record] = new(Key.F8),
        [ShortcutAction.Send] = new(Key.Enter),
        [ShortcutAction.NewLine] = new(Key.Enter, KeyModifiers.Shift),
        [ShortcutAction.Explain] = new(Key.E, KeyModifiers.Meta | KeyModifiers.Alt)
    };

    private static readonly string ShortcutPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "jarvishud", "shortcuts.json");
    private const string EditShortcutHint = "Нажмите на сочетание, чтобы изменить его.";
    private Dictionary<ShortcutAction, Shortcut> shortcuts = new(DefaultShortcuts);
    private ShortcutAction? editingShortcut;

    private void InitializeShortcuts()
    {
        try
        {
            if (File.Exists(ShortcutPath))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<ShortcutAction, Shortcut>>(File.ReadAllText(ShortcutPath));
                if (saved != null && saved.Count == DefaultShortcuts.Count &&
                    DefaultShortcuts.Keys.All(action => saved.TryGetValue(action, out var binding) && IsValidShortcut(action, binding)) &&
                    saved.Values.Distinct().Count() == saved.Count)
                    shortcuts = saved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Не удалось прочитать горячие клавиши: {ex.Message}");
        }
        AddHandler(KeyDownEvent, ShortcutKeyDown, RoutingStrategies.Tunnel);
        RefreshShortcutLabels();
    }

    private void OpenShortcutsClicked(object? sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        HideChatMenu();
        HideModelSettings();
        ShortcutOverlay.IsVisible = true;
        ShortcutPopup.Classes.Add("open");
        ShortcutHint.Text = EditShortcutHint;
        RecordShortcutButton.Focus();
    }

    private void CloseShortcutsClicked(object? sender, RoutedEventArgs e) => HideShortcuts();
    private void ShortcutBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        HideShortcuts();
        e.Handled = true;
    }

    private void HideShortcuts()
    {
        if (!ShortcutOverlay.IsVisible)
            return;
        ShortcutOverlay.IsVisible = false;
        ShortcutPopup.Classes.Remove("open");
        editingShortcut = null;
        RefreshShortcutLabels();
        DraftText.Focus();
    }

    private void EditShortcutClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } button || !Enum.TryParse<ShortcutAction>(tag, out var action))
            return;
        editingShortcut = action;
        RefreshShortcutLabels();
        button.Content = "Нажмите клавиши";
        button.Focus();
        ShortcutHint.Text = action == ShortcutAction.Explain
            ? "Выберите сочетание с Super (клавиша Windows). Esc отменяет."
            : "Нажмите новое сочетание. Esc отменяет.";
    }

    private void ShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (ModelOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                HideModelSettings();
                e.Handled = true;
            }
            return;
        }
        if (ShortcutOverlay.IsVisible)
        {
            if (editingShortcut is { } action)
                CaptureShortcut(e, action);
            else if (e.Key == Key.Escape)
            {
                HideShortcuts();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.Escape && dictating)
        {
            QueueInput(new(InputKind.DiscardDraft));
            e.Handled = true;
            return;
        }
        if (shortcuts[ShortcutAction.Record].Matches(e))
        {
            QueueInput(new(InputKind.Record));
            e.Handled = true;
        }
    }

    private void CaptureShortcut(KeyEventArgs e, ShortcutAction action)
    {
        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            editingShortcut = null;
            ShortcutHint.Text = EditShortcutHint;
            RefreshShortcutLabels();
            return;
        }
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var binding = new Shortcut(e.Key, e.KeyModifiers);
        if (!IsValidShortcut(action, binding))
        {
            ShortcutHint.Text = action == ShortcutAction.Explain
                ? "Используйте Super с буквой, цифрой или F1–F12."
                : "Используйте F1–F12, Ctrl или Alt с буквой либо Enter для ввода. Сочетания редактирования зарезервированы.";
            return;
        }
        if (shortcuts.Any(pair => pair.Key != action && pair.Value == binding))
        {
            ShortcutHint.Text = "Это сочетание уже назначено в Джарвисе.";
            return;
        }
        SaveShortcuts(new(shortcuts) { [action] = binding });
    }

    private static bool IsValidShortcut(ShortcutAction action, Shortcut binding)
    {
        const KeyModifiers supported = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta;
        if ((binding.Modifiers & ~supported) != 0)
            return false;
        bool letter = binding.Key is >= Key.A and <= Key.Z;
        bool digit = binding.Key is >= Key.D0 and <= Key.D9;
        bool functionKey = binding.Key is >= Key.F1 and <= Key.F12;
        if (action == ShortcutAction.Explain)
            return (letter || digit || functionKey) && binding.Modifiers.HasFlag(KeyModifiers.Meta);
        if (binding.Modifiers.HasFlag(KeyModifiers.Meta))
            return false;
        if (binding.Modifiers == KeyModifiers.Control && binding.Key is Key.A or Key.C or Key.V or Key.X or Key.Y or Key.Z)
            return false;
        return functionKey ||
            (binding.Key == Key.Enter && action != ShortcutAction.Record) ||
            ((letter || digit) && (binding.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0);
    }

    private void ResetShortcutsClicked(object? sender, RoutedEventArgs e) => SaveShortcuts(new(DefaultShortcuts));

    private void SaveShortcuts(Dictionary<ShortcutAction, Shortcut> updated)
    {
        try
        {
            string directory = Path.GetDirectoryName(ShortcutPath)!;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(updated));
                File.Move(temporary, ShortcutPath, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShortcutHint.Text = "Не удалось сохранить сочетания.";
            Console.Error.WriteLine(ex.Message);
            return;
        }

        bool explainChanged = shortcuts[ShortcutAction.Explain] != updated[ShortcutAction.Explain];
        shortcuts = updated;
        editingShortcut = null;
        RefreshShortcutLabels();
        ShortcutHint.Text = explainChanged
            ? "Сохранено. GNOME сообщит, если сочетание уже занято."
            : "Сочетания сохранены.";
    }

    private void RefreshShortcutLabels()
    {
        RecordShortcutButton.Content = shortcuts[ShortcutAction.Record].Display;
        SendShortcutButton.Content = shortcuts[ShortcutAction.Send].Display;
        NewLineShortcutButton.Content = shortcuts[ShortcutAction.NewLine].Display;
        ExplainShortcutButton.Content = shortcuts[ShortcutAction.Explain].Display;
        ToolTip.SetTip(RecordButton, $"Записать голосовое сообщение · {RecordShortcutButton.Content}");
        ToolTip.SetTip(SendButton, $"Отправить · {SendShortcutButton.Content}");
        EmptyChatHint.Text = $"Напишите сообщение или нажмите {RecordShortcutButton.Content} для записи.";
    }
}
