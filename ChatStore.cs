using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JarvisHUD;

internal sealed record ChatMessage(bool IsUser, string Text, AnswerSource[]? Sources = null, string? ContextRequest = null)
{
    public string Sender => IsUser ? "Вы" : "Джарвис";
}

internal sealed class ChatSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = "Новый чат";
    public ObservableCollection<ChatMessage> Messages { get; init; } = [];
    public string? WeatherCity { get; set; }

    [JsonIgnore]
    public string Draft { get; set; } = "";
}

internal sealed class ChatStore
{
    private readonly string path;

    public ChatStore()
    {
        string? state = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(state) || !Path.IsPathRooted(state))
            state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        path = Path.Combine(state, "jarvishud", "chats.json");
    }

    internal ChatStore(string storagePath) => path = storagePath;

    public List<ChatSession> Chats { get; init; } = [];
    public Guid ActiveId { get; set; }

    public static ChatStore Load()
    {
        var store = new ChatStore();
        if (!File.Exists(store.path))
            return store;
        using var input = File.OpenRead(store.path);
        return Read(input);
    }

    internal static ChatStore Read(Stream input)
    {
        var store = JsonSerializer.Deserialize<ChatStore>(input);
        if (store?.Chats == null || store.Chats.Exists(chat =>
            chat?.Messages == null || chat.Title == null || chat.Messages.Contains(null!)))
            throw new JsonException("Повреждённая история чатов.");
        return store;
    }

    public void Save()
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporary, options))
                JsonSerializer.Serialize(output, this);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
