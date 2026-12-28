using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

[SupportedOSPlatform("windows")]
internal static class WindowsVoice
{
    public static Task SpeakAsync(string text, CancellationToken token) => Task.Run(() =>
    {
        object? instance = null, output = null, russian = null;
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (type == null || (instance = Activator.CreateInstance(type)) == null) return;
            dynamic voice = instance;
            token.ThrowIfCancellationRequested();
            try
            {
                voice.Speak(text, 17); // asynchronous, literal text (not XML)
            }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x8004503A))
            {
                // Some Windows sessions have a working wave mapper but no default SAPI output token.
                output = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMMAudioOut", true)!);
                voice.AudioOutputStream = output;
                const string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\TTS_MS_RU-RU_IRINA_11.0";
                if (Microsoft.Win32.Registry.GetValue(key, "", null) != null)
                {
                    russian = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpObjectToken", true)!);
                    ((dynamic)russian!).SetId(key, "", false);
                    voice.Voice = russian;
                }
                token.ThrowIfCancellationRequested();
                voice.Speak(text, 17);
            }
            long start = Environment.TickCount64;
            while (!voice.WaitUntilDone(80))
            {
                if (token.IsCancellationRequested || Environment.TickCount64 - start > 60000)
                {
                    voice.Speak("", 3); // purge pending audio
                    token.ThrowIfCancellationRequested();
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"Системный голос недоступен: {ex.Message}");
        }
        finally
        {
            if (instance != null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
            if (output != null && Marshal.IsComObject(output)) Marshal.ReleaseComObject(output);
            if (russian != null && Marshal.IsComObject(russian)) Marshal.ReleaseComObject(russian);
        }
    }, token);
}
