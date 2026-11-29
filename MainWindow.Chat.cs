using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace JarvisHUD;

internal sealed record ChatRow(Guid Id, string Title);

public partial class MainWindow
{
    private readonly record struct ChatRequest(Guid ChatId, string Text, bool ExplainSelection = false);
    private readonly record struct ChatContext(ChatModels.DialogueTurn[] History, string? WeatherCity);

    private ChatStore chats = new();
    private ChatSession activeChat = null!;
    private bool updatingChatList;
    private bool chatStorageAvailable = true;
    private Guid? pendingChatDeletion;
    private Guid? thinkingChat;

    private void InitializeChats()
    {
        try
        {
            chats = ChatStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            chatStorageAvailable = false;
            Console.Error.WriteLine($"Не удалось прочитать историю чатов: {ex.Message}");
            StorageWarning.Text = "История открыта только на этот сеанс";
            StorageWarning.IsVisible = true;
        }

        if (chats.Chats.Count == 0)
            chats.Chats.Add(new ChatSession());

        activeChat = chats.Chats.Find(chat => chat.Id == chats.ActiveId) ?? chats.Chats[0];
        RefreshChatList();
        DisplayActiveChat();
    }

    private void NewChatClicked(object? sender, RoutedEventArgs e)
    {
        StartNewChat();
        DraftText.Focus();
    }

    private void StartNewChat()
    {
        var chat = new ChatSession();
        chats.Chats.Insert(0, chat);
        SelectChat(chat);
        RefreshChatList();
        HideChatMenu();
    }

    private void ChatSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!updatingChatList && ChatList.SelectedItem is ChatRow row &&
            chats.Chats.Find(chat => chat.Id == row.Id) is { } chat)
        {
            SelectChat(chat);
            HideChatMenu();
            DraftText.Focus();
        }
    }

    private void ChatMenuClicked(object? sender, RoutedEventArgs e)
    {
        HideModelSettings();
        if (ChatMenuOverlay.IsVisible)
        {
            HideChatMenu();
            DraftText.Focus();
            return;
        }
        ChatMenuOverlay.IsVisible = true;
        ChatPopup.Classes.Add("open");
        ChatList.Focus();
    }

    private void ChatMenuBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        HideChatMenu();
        DraftText.Focus();
        e.Handled = true;
    }

    private void HideChatMenu()
    {
        ChatMenuOverlay.IsVisible = false;
        ChatPopup.Classes.Remove("open");
        DismissChatDeletion();
    }

    private void RequestChatDeletion(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id } || chats.Chats.Find(chat => chat.Id == id) is not { } target)
            return;

        e.Handled = true;
        pendingChatDeletion = id;
        ChatDeletionTitle.Text = $"«{target.Title}» и его сообщения будут удалены.";
        ChatPicker.IsVisible = false;
        ChatDeletion.IsVisible = true;
        CancelChatDeletionButton.Focus();
    }

    private void CancelChatDeletion(object? sender, RoutedEventArgs e)
    {
        DismissChatDeletion();
        ChatList.Focus();
    }

    private void DismissChatDeletion()
    {
        pendingChatDeletion = null;
        ChatDeletion.IsVisible = false;
        ChatDeletionError.IsVisible = false;
        ChatPicker.IsVisible = true;
    }

    private void ConfirmChatDeletion(object? sender, RoutedEventArgs e)
    {
        if (pendingChatDeletion is not { } id)
            return;

        var remaining = chats.Chats.Where(chat => chat.Id != id).ToList();
        var nextChat = activeChat.Id == id ? remaining.FirstOrDefault() ?? new ChatSession() : activeChat;
        if (remaining.Count == 0)
            remaining.Add(nextChat);

        var updated = new ChatStore { Chats = remaining, ActiveId = nextChat.Id };
        if (!SaveChats(updated))
        {
            ChatDeletionError.Text = "Не удалось сохранить изменения. Чат сохранён.";
            ChatDeletionError.IsVisible = true;
            return;
        }

        chats = updated;
        if (nextChat != activeChat)
        {
            activeChat = nextChat;
            DisplayActiveChat();
            QueueInput(new(InputKind.DiscardDraft));
        }
        RefreshChatList();
        DismissChatDeletion();
        ChatList.Focus();
    }

    private void SelectChat(ChatSession chat)
    {
        if (activeChat == chat)
            return;
        activeChat.Draft = DraftText.Text ?? "";
        activeChat = chat;
        chats.ActiveId = chat.Id;
        DisplayActiveChat();
        SaveChats();
    }

    private void RefreshChatList()
    {
        updatingChatList = true;
        var rows = chats.Chats.Select(chat => new ChatRow(chat.Id, chat.Title)).ToArray();
        ChatList.ItemsSource = rows;
        ChatList.SelectedItem = rows.FirstOrDefault(row => row.Id == activeChat.Id);
        updatingChatList = false;
    }

    private void DisplayActiveChat()
    {
        ChatTitle.Text = activeChat.Title;
        ChatMessages.ItemsSource = activeChat.Messages;
        ChatEmpty.IsVisible = activeChat.Messages.Count == 0;
        RefreshThinkingIndicator();
        DraftText.Text = activeChat.Draft;
        ScrollChatToEnd();
    }

    private void ScrollChatToEnd() =>
        Dispatcher.UIThread.Post(MessageScroll.ScrollToEnd, DispatcherPriority.Loaded);

    private static string MakeChatTitle(string text)
    {
        string firstLine = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        int[] elements = System.Globalization.StringInfo.ParseCombiningCharacters(firstLine);
        return elements.Length <= 35 ? firstLine : firstLine[..elements[35]] + "…";
    }

    private void RefreshThinkingIndicator()
    {
        bool show = thinkingChat == activeChat.Id;
        ThinkingIndicator.IsVisible = show;
        ThinkingRing.Classes.Set("active", show);
    }

    private async Task<bool> AddChatMessageAsync(Guid chatId, ChatMessage message,
        bool beginThinking = false, bool endThinking = false) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (endThinking && thinkingChat == chatId)
                thinkingChat = null;
            var chat = chats.Chats.Find(chat => chat.Id == chatId);
            if (chat == null)
                return false;

            if (chat.Messages.Count == 0 && message.IsUser)
            {
                chat.Title = MakeChatTitle(message.Text);
                RefreshChatList();
            }

            chat.Messages.Add(message);
            if (beginThinking)
                thinkingChat = chatId;
            if (chat == activeChat)
            {
                ChatTitle.Text = chat.Title;
                ChatEmpty.IsVisible = false;
                RefreshThinkingIndicator();
                ScrollChatToEnd();
            }
            SaveChats();
            return true;
        });

    private async Task<ChatContext> ReadChatContextAsync(Guid chatId) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ChatSession? chat = chats.Chats.Find(session => session.Id == chatId);
            var turns = chat?.Messages.Where(message => message.ContextRequest != null)
                .TakeLast(RememberedTurns)
                .Select(message => new ChatModels.DialogueTurn(message.ContextRequest!, message.Text))
                .ToArray() ?? [];
            return new ChatContext(turns, chat?.WeatherCity);
        });

    private async Task<string?> ReadPreviousRequestAsync(Guid chatId) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var messages = chats.Chats.Find(chat => chat.Id == chatId)?.Messages;
            // The current request has already been saved as the last message.
            if (messages is { Count: >= 3 } && !messages[^2].IsUser && messages[^3].IsUser)
                return messages[^2].ContextRequest ?? messages[^3].Text;
            return null;
        });

    private async Task SetChatWeatherAsync(Guid chatId, string? city)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (chats.Chats.Find(chat => chat.Id == chatId) is { } chat && chat.WeatherCity != city)
            {
                chat.WeatherCity = city;
                SaveChats();
            }
        });
    }

    private bool SaveChats(ChatStore? updated = null)
    {
        if (!chatStorageAvailable)
            return false;
        try
        {
            (updated ?? chats).Save();
            StorageWarning.IsVisible = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Не удалось сохранить историю чатов: {ex.Message}");
            StorageWarning.Text = "Не удалось сохранить историю";
            StorageWarning.IsVisible = true;
            return false;
        }
    }
}
