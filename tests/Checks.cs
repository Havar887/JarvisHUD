using System;
using System.IO;
using System.Text.Json;
using JarvisHUD;
public static partial class CheckJarvis
{
    private static void Check(bool result, string name)
    {
        if (!result) throw new Exception(name);
        Console.WriteLine("OK " + name);
    }

    public static async System.Threading.Tasks.Task Main()
    {
        Check(DailyTools.Calculate("посчитай 17% от 850")?.Contains("144,5") == true, "percent");
        Check(DailyTools.ClockReply("который час", DateTimeOffset.UnixEpoch)!.Contains("00:00"), "clock");
        Check(DailyTools.ClockReply(VoiceCommands.Normalize("Который сейчас час?"), DateTimeOffset.UnixEpoch)
            ?.Contains("00:00") == true, "dictated clock");
        Check(DailyTools.ClockReply(VoiceCommands.Normalize("которые сейчас час."), DateTimeOffset.UnixEpoch)
            ?.Contains("00:00") == true, "Whisper clock variant");
        Check(DailyTools.TryTimer("поставь таймер на пять секунд", out var seconds) &&
            seconds == TimeSpan.FromSeconds(5), "short timer");
        Check(VoiceCommands.Parse("Джарвис, новый разговор.").Action == VoiceAction.NewConversation, "new chat");
        Check(VoiceCommands.Parse("Спрячься").Action == VoiceAction.Hide, "hide");
        Check(VoiceCommands.Parse("Полный выход").Action == VoiceAction.Exit, "exit");
        Check(DailyTools.TryTimer("поставь таймер на пять минут", out var t) && t.TotalMinutes == 5, "timer");
        Check(WindowsDesktop.Target(VoiceCommands.Parse("Открой стим").Application) == "steam://open/main", "Steam");
        Check(VoiceCommands.Parse("Как закрыть браузер?").Action == VoiceAction.None, "question");
        Check(VoiceCommands.Parse("не открывай стим").Action == VoiceAction.None, "negation");
        Check(VoiceCommands.Parse("Открой стим & calc").Action == VoiceAction.None, "unexpected arguments");
        Check(WindowsDesktop.Execute(VoiceCommands.Parse("Закрой браузер")).Contains("вручную"), "no process kill");
        await CheckServices();
        var folder = Directory.CreateTempSubdirectory("jarvis-test-");
        try
        {
            var path = Path.Combine(folder.FullName, "чаты.json");
            var store = new ChatStore(path);
            store.Chats.Add(new ChatSession { Title = "Тест" });
            store.Save();
            store.Chats[0].Messages.Add(new ChatMessage(true, "Привет"));
            store.Save();
            Check(JsonSerializer.Deserialize<ChatStore>(File.ReadAllText(path))!.Chats[0].Messages[0].Text == "Привет", "chat roundtrip");
            var wav = Path.Combine(folder.FullName, "voice.wav");
            var pcm = new byte[MicrophoneCapture.FrameBytes];
            MicrophoneCapture.WriteWave(wav, pcm);
            var bytes = File.ReadAllBytes(wav);
            using var stream = new MemoryStream();
            MicrophoneCapture.WriteWave(stream, pcm);
            Check(stream.ToArray().AsSpan().SequenceEqual(bytes), "in-memory WAV");
            Check(MicrophoneCapture.GetLevel(pcm) == 0, "silent frame");
            Check(MicrophoneCapture.GetLevel([0, 128, 0, 128]) == 1, "full scale PCM");
            Check(bytes.Length == 44 + 1280 && BitConverter.ToInt32(bytes,24) == 16000 &&
                BitConverter.ToInt16(bytes,22) == 1 && BitConverter.ToInt16(bytes,34) == 16, "PCM 16 kHz mono");
        }
        finally { folder.Delete(true); }
    }
}
