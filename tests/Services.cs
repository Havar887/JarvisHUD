using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using JarvisHUD;

public static partial class CheckJarvis
{
    private sealed class Stub(HttpStatusCode status, string media) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            if (request.Method != HttpMethod.Post || request.RequestUri?.Host != "api.elevenlabs.io" ||
                !request.Headers.Contains("xi-api-key") ||
                body.RootElement.GetProperty("model_id").GetString() != "eleven_multilingual_v2" ||
                body.RootElement.GetProperty("text").GetString() != "Тест")
                throw new Exception("Invalid TTS request");
            return new HttpResponseMessage(status) { Content = new StringContent("fixture", Encoding.UTF8, media) };
        }
    }

    private static async Task CheckServices()
    {
        foreach (var (status, media, expected) in new[] {
            (200, "audio/mpeg", ""), (200, "application/json", "аудиопоток"),
            (401, "application/json", "401"), (402, "application/json", "кредитов"),
            (429, "application/json", "лимит") })
        {
            using var http = new HttpClient(new Stub((HttpStatusCode)status, media));
            var provider = new ElevenLabsSpeech(http, "fixture", "test");
            try
            {
                using var response = await provider.OpenAudioAsync("Тест", default);
                Check(expected == "", "ElevenLabs mock stream");
            }
            catch (IOException ex)
            {
                Check(expected.Length > 0 && ex.Message.Contains(expected), $"ElevenLabs mock {status}");
            }
        }

        var profile = new ChatModelProfile(Guid.NewGuid(), ChatModelProvider.Ollama, "test");
        using var request = ChatModels.CreateRequest(profile, "role", "question",
            [new ChatModels.DialogueTurn("first", "answer")]);
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
        var messages = json.RootElement.GetProperty("messages");
        Check(request.RequestUri!.IsLoopback && messages.GetArrayLength() == 4 &&
            messages[2].GetProperty("content").GetString() == "answer", "local context");
        foreach (string invalid in new[] {"null", "{\"Chats\":null}", "{\"Chats\":[null]}", "{\"Chats\":[{\"Messages\":[null]}]}"})
        {
            try { ChatStore.Read(new MemoryStream(Encoding.UTF8.GetBytes(invalid))); throw new Exception("bad history accepted"); }
            catch (JsonException) { Check(true, "invalid history rejected"); }
        }
        Check(WindowsDesktop.Target(VoiceCommands.Parse("Открой настройки.").Application) == "ms-settings:", "Windows settings");
        Check(WindowsDesktop.Target(VoiceCommands.Parse("Запусти браузер").Application) == "https://www.google.com/", "browser");
        Check(VoiceCommands.Parse("Открой настройки?").Action == VoiceAction.None, "ambiguous launch");
    }
}
