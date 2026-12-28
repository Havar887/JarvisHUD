using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace JarvisHUD;

// WinMM records directly into a ring of 40 ms PCM frames. No audio callback
// crosses into managed code. The existing recognizer and WAV encoder share this format.
internal sealed class WindowsMicrophone : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format
    {
        public ushort Tag, Channels;
        public uint Rate, BytesPerSecond;
        public ushort Alignment, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public IntPtr Data;
        public uint Capacity, Recorded;
        public UIntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr handle);

    private static readonly uint Size = (uint)Marshal.SizeOf<Header>();
    private readonly IntPtr[] buffers = new IntPtr[16];
    private IntPtr handle;
    private int prepared, next;

    private static void Check(uint code)
    {
        if (code != 0)
            throw new IOException($"Микрофон Windows недоступен (WinMM {code}). Проверьте устройство и разрешения.");
    }

    public WindowsMicrophone()
    {
        var format = new Format { Tag = 1, Channels = 1, Rate = MicrophoneCapture.SampleRate,
            BytesPerSecond = MicrophoneCapture.SampleRate * 2, Alignment = 2, Bits = 16 };
        uint device = uint.TryParse(Environment.GetEnvironmentVariable("JARVISHUD_MIC_DEVICE"), out var index)
            ? index : uint.MaxValue;
        Check(waveInOpen(out handle, device, ref format, IntPtr.Zero, IntPtr.Zero, 0));
        try
        {
            for (int i = 0; i < buffers.Length; i++)
            {
                var p = buffers[i] = Marshal.AllocHGlobal((int)Size + MicrophoneCapture.FrameBytes);
                Marshal.StructureToPtr(new Header { Data = p + (int)Size, Capacity = MicrophoneCapture.FrameBytes }, p, false);
                Check(waveInPrepareHeader(handle, p, Size));
                prepared++;
                Check(waveInAddBuffer(handle, p, Size));
            }
            Check(waveInStart(handle));
        }
        catch { Dispose(); throw; }
    }

    public async Task ReadAsync(byte[] frame, CancellationToken token)
    {
        var p = buffers[next];
        long start = Environment.TickCount64;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var header = Marshal.PtrToStructure<Header>(p);
            if ((header.Flags & 1) != 0) // WHDR_DONE
            {
                if (header.Recorded != MicrophoneCapture.FrameBytes)
                    throw new IOException("Неполный кадр микрофона Windows.");
                Marshal.Copy(header.Data, frame, 0, MicrophoneCapture.FrameBytes);
                Check(waveInAddBuffer(handle, p, Size));
                next = (next + 1) % buffers.Length;
                return;
            }
            if (Environment.TickCount64 - start > 4000)
                throw new IOException("Микрофон Windows не передаёт звук.");
            await Task.Delay(10, token).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (handle == IntPtr.Zero) return;
        waveInReset(handle);
        for (int i = 0; i < buffers.Length; i++)
        {
            // Never free memory still owned by a driver.
            if (i >= prepared || waveInUnprepareHeader(handle, buffers[i], Size) == 0)
                Marshal.FreeHGlobal(buffers[i]);
        }
        waveInClose(handle);
        handle = IntPtr.Zero;
    }
}
