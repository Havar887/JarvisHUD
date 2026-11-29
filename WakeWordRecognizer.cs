using System;
using System.IO;
using System.Runtime.InteropServices;

namespace JarvisHUD;

internal sealed class WakeWordRecognizer : IDisposable
{
    private readonly IntPtr model;
    private IntPtr recognizer;

    public WakeWordRecognizer(string modelPath, float sampleRate)
    {
        if (!Directory.Exists(modelPath))
            throw new DirectoryNotFoundException($"Папка модели Vosk не найдена: {modelPath}");

        vosk_set_log_level(-1);
        model = vosk_model_new(modelPath);
        if (model == IntPtr.Zero)
            throw new InvalidDataException("Не удалось загрузить модель Vosk.");

        try
        {
            recognizer = vosk_recognizer_new(model, sampleRate);
            if (recognizer == IntPtr.Zero)
                throw new InvalidOperationException("Не удалось запустить распознавание слова активации.");
        }
        catch
        {
            vosk_model_free(model);
            throw;
        }
    }

    public void Reset() => vosk_recognizer_reset(recognizer);

    public string? AcceptFrame(byte[] frame)
    {
        int result = vosk_recognizer_accept_waveform(recognizer, frame, frame.Length);
        if (result < 0)
            throw new IOException("Vosk не удалось обработать звук с микрофона.");

        IntPtr json = result == 0
            ? vosk_recognizer_partial_result(recognizer)
            : vosk_recognizer_result(recognizer);
        return Marshal.PtrToStringUTF8(json);
    }

    public void Dispose()
    {
        if (recognizer == IntPtr.Zero)
            return;
        vosk_recognizer_free(recognizer);
        recognizer = IntPtr.Zero;
        vosk_model_free(model);
    }

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vosk_set_log_level(int level);

    // The C API can return a null handle when model loading fails.
    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vosk_model_new([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vosk_model_free(IntPtr handle);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vosk_recognizer_new(IntPtr modelHandle, float sampleRate);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vosk_recognizer_free(IntPtr handle);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vosk_recognizer_reset(IntPtr handle);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern int vosk_recognizer_accept_waveform(IntPtr handle, [In] byte[] data, int length);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vosk_recognizer_result(IntPtr handle);

    [DllImport("libvosk", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vosk_recognizer_partial_result(IntPtr handle);
}
