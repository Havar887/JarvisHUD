using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

internal sealed class ElevenLabsSpeech(HttpClient client, string apiKey, string? voiceId)
{
    private const string EldrinVoiceId = "6WwXjDDEMyNmFG95zycZ";
    private const string GeorgeVoiceId = "JBFqnCBsd6RMkjVDRZzb";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(20);
    private static readonly string ConfigDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "jarvishud");
    private static readonly string ApiKeyPath = Path.Combine(ConfigDirectory, "elevenlabs-api-key");
    private readonly Uri endpoint = new(
        $"https://api.elevenlabs.io/v1/text-to-speech/{Uri.EscapeDataString(voiceId ?? EldrinVoiceId)}/stream?output_format=mp3_44100_128");

    public string VoiceLabel => voiceId switch
    {
        null or EldrinVoiceId => "ElevenLabs · Eldrin",
        GeorgeVoiceId => "ElevenLabs · George",
        _ => "ElevenLabs · Свой голос"
    };

    private static string? EnvironmentApiKey => Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY")?.Trim();
    public static bool UsesEnvironmentKey => !string.IsNullOrEmpty(EnvironmentApiKey);

    public static ElevenLabsSpeech? FromConfiguration()
    {
        string? key = EnvironmentApiKey;
        if (string.IsNullOrEmpty(key))
            key = ReadSetting(ApiKeyPath);
        return string.IsNullOrEmpty(key) ? null : FromKey(key);
    }

    public static ElevenLabsSpeech FromKey(string key)
    {
        string? voiceId = Environment.GetEnvironmentVariable("JARVISHUD_ELEVENLABS_VOICE_ID")?.Trim();
        if (string.IsNullOrEmpty(voiceId))
            voiceId = ReadSetting(Path.Combine(ConfigDirectory, "elevenlabs-voice-id"));
        return new(Client, key, string.IsNullOrEmpty(voiceId) ? null : voiceId);
    }

    private static string? ReadSetting(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Не удалось прочитать настройку ElevenLabs: {Path.GetFileName(path)}.");
        }
        return null;
    }

    public void SaveKey()
    {
        Directory.CreateDirectory(ConfigDirectory);
        string temporary = Path.Combine(ConfigDirectory, Path.GetRandomFileName());
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var writer = new StreamWriter(new FileStream(temporary, options)))
                writer.WriteLine(apiKey);
            File.Move(temporary, ApiKeyPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<HttpResponseMessage> OpenAudioAsync(string text, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(RequestLimit);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new { text, model_id = "eleven_multilingual_v2" })
        };
        if (!request.Headers.TryAddWithoutValidation("xi-api-key", apiKey))
            throw new IOException("Не удалось передать API-ключ ElevenLabs.");

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ElevenLabs не начал озвучивание вовремя.");
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            string? media = response.Content.Headers.ContentType?.MediaType;
            if (response.Content.Headers.ContentLength != 0 &&
                (media?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true ||
                 media == "application/octet-stream"))
                return response;
            response.Dispose();
            throw new IOException("ElevenLabs не вернул аудиопоток.");
        }

        var status = response.StatusCode;
        response.Dispose();
        throw new IOException(status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                $"ElevenLabs отклонил запрос (HTTP {(int)status}). Проверьте API-ключ и доступ к голосу.",
            HttpStatusCode.PaymentRequired => "Для этого голоса ElevenLabs нужен платный тариф или больше кредитов.",
            HttpStatusCode.NotFound => "Голос ElevenLabs не найден. Проверьте Voice ID.",
            HttpStatusCode.TooManyRequests => "Достигнут лимит запросов ElevenLabs.",
            _ => $"ElevenLabs вернул HTTP {(int)status}."
        });
    }
}
