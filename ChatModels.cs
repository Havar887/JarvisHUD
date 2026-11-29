using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal enum ChatModelProvider { Gemini, Ollama, Compatible }

internal sealed record ChatModelProfile(
    Guid Id, ChatModelProvider Provider, string Model, string? BaseUrl = null, string? ApiKey = null)
{
    public const string DefaultGeminiModel = "gemini-3.6-flash";
    public static readonly ChatModelProfile DefaultOllama = new(Guid.Empty, ChatModelProvider.Ollama,
        Environment.GetEnvironmentVariable("JARVISHUD_OLLAMA_MODEL")?.Trim() is { Length: > 0 } configured
            ? configured : "qwen3:4b-instruct");

    [JsonIgnore]
    public string Label => Provider switch
    {
        ChatModelProvider.Gemini => $"Gemini · {Model}",
        ChatModelProvider.Ollama => $"Ollama · {Model}",
        _ => $"{Model} · {Endpoint?.Authority}"
    };

    public override string ToString() => Label;

    [JsonIgnore]
    public string Icon
    {
        get
        {
            string name = Model.ToLowerInvariant();
            if (Provider == ChatModelProvider.Gemini || name.Contains("gemini")) return "gemini";
            if (name.Contains("claude")) return "claude";
            if (name.Contains("deepseek")) return "deepseek";
            if (name.Contains("qwen") || name.Contains("qwq")) return "qwen";
            if (name.Contains("gpt") || name.StartsWith("openai/") || name.Split('/')[^1] is
                "o1" or "o1-mini" or "o1-preview" or "o3" or "o3-mini" or "o3-pro" or "o4-mini") return "openai";
            if (name.Contains("mistral") || name.Contains("mixtral") || name.Contains("codestral")) return "mistral";
            if (name.Contains("llama")) return "meta";
            if (name.Contains("grok")) return "grok";
            if (name.Contains("kimi")) return "kimi";
            if (name.Contains("gemma")) return "gemma";
            if (name.Contains("sonar") || name.Contains("perplexity")) return "perplexity";
            return Provider == ChatModelProvider.Ollama ? "ollama" : "custom";
        }
    }

    [JsonIgnore]
    public Uri? Endpoint => Provider switch
    {
        ChatModelProvider.Gemini => new Uri("https://generativelanguage.googleapis.com/v1beta/openai/chat/completions"),
        ChatModelProvider.Ollama => new Uri("http://127.0.0.1:11434/v1/chat/completions"),
        ChatModelProvider.Compatible => CompatibleEndpoint(BaseUrl),
        _ => null
    };

    [JsonIgnore]
    public bool IsUsable => !string.IsNullOrWhiteSpace(Model) && Endpoint is { } endpoint &&
        (Provider != ChatModelProvider.Gemini || !string.IsNullOrWhiteSpace(ApiKey)) &&
        (string.IsNullOrEmpty(ApiKey) || (endpoint.Scheme == Uri.UriSchemeHttps || endpoint.IsLoopback) &&
            !ApiKey.Any(char.IsWhiteSpace) && !ApiKey.Any(char.IsControl));

    private static Uri? CompatibleEndpoint(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            (uri.UserInfo.Length + uri.Query.Length + uri.Fragment.Length != 0))
            return null;

        string path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0)
            path = "/v1";
        if (!path.EndsWith("/chat/completions", StringComparison.Ordinal))
            path += "/chat/completions";
        return new UriBuilder(uri) { Path = path }.Uri;
    }
}

internal sealed record ChatModelSettings(Guid ActiveId, ChatModelProfile[] Profiles)
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "jarvishud", "models.json");

    [JsonIgnore]
    public ChatModelProfile Active => Profiles.FirstOrDefault(profile => profile.Id == ActiveId) ?? ChatModelProfile.DefaultOllama;

    public static ChatModelSettings Load()
    {
        if (File.Exists(SettingsPath))
        {
            try
            {
                using var input = File.OpenRead(SettingsPath);
                if (JsonSerializer.Deserialize<ChatModelSettings>(input) is { Profiles: { } profiles } settings)
                {
                    var valid = profiles.OfType<ChatModelProfile>().Where(profile => profile.IsUsable)
                        .DistinctBy(profile => profile.Id).ToList();
                    if (valid.All(profile => profile.Id != Guid.Empty))
                        valid.Insert(0, ChatModelProfile.DefaultOllama);
                    return new(settings.ActiveId, valid.ToArray());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.Error.WriteLine("Не удалось прочитать настройки моделей.");
            }
        }
        return new(Guid.Empty, [ChatModelProfile.DefaultOllama]);
    }

    public void Save()
    {
        string directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporary, options))
                JsonSerializer.Serialize(output, this);
            File.Move(temporary, SettingsPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

internal static class ChatModels
{
    private static readonly HttpClient Local = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };
    private static readonly HttpClient Remote = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    internal readonly record struct DialogueTurn(string Request, string Reply);
    private sealed record RequestMessage(string Role, string Content);
    private sealed record ChatResponse(ChatChoice[]? Choices);
    private sealed record ChatChoice(ResponseMessage? Message);
    private sealed record ResponseMessage(string? Content);

    public static async Task<string> GetReplyAsync(ChatModelProfile profile, string systemPrompt, string prompt,
        IReadOnlyCollection<DialogueTurn> history, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(profile, systemPrompt, prompt, history);
        var client = request.RequestUri!.IsLoopback ? Local : Remote;
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Проверьте API-ключ и доступ к модели.",
                HttpStatusCode.NotFound when profile.Provider == ChatModelProvider.Ollama =>
                    $"Модель {profile.Model} не найдена в Ollama. Сначала загрузите её.",
                HttpStatusCode.NotFound => "Проверьте имя модели и адрес API.",
                HttpStatusCode.PaymentRequired => "Для запроса нужны средства или кредиты в аккаунте провайдера.",
                HttpStatusCode.TooManyRequests => "Провайдер ограничил запросы. Проверьте квоту или повторите позже.",
                _ => $"Сервер модели ответил HTTP {(int)response.StatusCode}."
            });

        var result = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken);
        if (result?.Choices is not { Length: > 0 } choices ||
            choices[0]?.Message?.Content?.Trim() is not { Length: > 0 } reply)
            throw new InvalidOperationException("Модель вернула пустой ответ.");
        return reply;
    }

    internal static HttpRequestMessage CreateRequest(ChatModelProfile profile, string systemPrompt, string prompt,
        IReadOnlyCollection<DialogueTurn> history)
    {
        if (!profile.IsUsable)
            throw new InvalidOperationException("Проверьте адрес, имя модели и API-ключ в настройках.");

        var messages = new List<RequestMessage>(2 + history.Count * 2) { new("system", systemPrompt) };
        foreach (var turn in history)
        {
            messages.Add(new("user", turn.Request));
            messages.Add(new("assistant", turn.Reply));
        }
        messages.Add(new("user", prompt));

        var body = new Dictionary<string, object>
        {
            ["model"] = profile.Model,
            ["stream"] = false,
            ["messages"] = messages
        };
        if (profile.Provider == ChatModelProvider.Ollama)
            body["max_tokens"] = 160;
        if (profile.Provider == ChatModelProvider.Gemini)
            body["reasoning_effort"] = "low";

        var request = new HttpRequestMessage(HttpMethod.Post, profile.Endpoint) { Content = JsonContent.Create(body) };
        if (!string.IsNullOrEmpty(profile.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", profile.ApiKey);
        return request;
    }
}
