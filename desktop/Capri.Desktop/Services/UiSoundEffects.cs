using System.IO;
using System.Runtime.InteropServices;

namespace Capri.Desktop.Services;

/// <summary>
/// Ultra-subtle procedural UI hover tick and voice listening chimes synthesized
/// once in memory (zero external audio files, zero MediaPlayer overhead).
/// </summary>
public static class UiSoundEffects
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(byte[] pszSound, IntPtr hmod, uint fdwSound);

    private static readonly byte[] HoverTickWav = BuildSoftSweepWav(
        durationMs: 18,
        startHz: 1420.0,
        endHz: 960.0,
        amplitude: 0.042,
        secondToneStartHz: 0,
        secondToneEndHz: 0);

    private static readonly byte[] VoiceStartWav = BuildSoftSweepWav(
        durationMs: 78,
        startHz: 640.0,
        endHz: 680.0,
        amplitude: 0.095,
        secondToneStartHz: 880.0,
        secondToneEndHz: 940.0);

    private static readonly byte[] VoiceStopWav = BuildSoftSweepWav(
        durationMs: 72,
        startHz: 760.0,
        endHz: 720.0,
        amplitude: 0.085,
        secondToneStartHz: 540.0,
        secondToneEndHz: 500.0);

    private static long _lastHoverTicks;

    public static volatile bool Enabled = true;

    public static void PlayHoverTick()
    {
        if (!Enabled) return;
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastHoverTicks);
        if (now - prev < 55) return;
        if (Interlocked.CompareExchange(ref _lastHoverTicks, now, prev) != prev) return;
        PlaySafe(HoverTickWav);
    }

    public static void PlayVoiceStart()
    {
        if (!Enabled) return;
        PlaySafe(VoiceStartWav);
    }

    public static void PlayVoiceStop()
    {
        if (!Enabled) return;
        PlaySafe(VoiceStopWav);
    }

    private static void PlaySafe(byte[] wav)
    {
        try
        {
            PlaySound(wav, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch
        {
        }
    }

    private static byte[] BuildSoftSweepWav(
        int durationMs,
        double startHz,
        double endHz,
        double amplitude,
        double secondToneStartHz,
        double secondToneEndHz)
    {
        const int sampleRate = 22050;
        int totalSamples = Math.Max(64, (sampleRate * durationMs) / 1000);
        int half = secondToneStartHz > 0 ? totalSamples / 2 : totalSamples;

        using var ms = new MemoryStream(44 + totalSamples * 2);
        using var bw = new BinaryWriter(ms);

        int dataBytes = totalSamples * 2;
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        double phase = 0.0;
        for (int i = 0; i < totalSamples; i++)
        {
            bool inSecond = secondToneStartHz > 0 && i >= half;
            int localIdx = inSecond ? (i - half) : i;
            int segLen = inSecond ? (totalSamples - half) : half;
            double t = segLen > 1 ? (double)localIdx / (segLen - 1) : 1.0;

            double f0 = inSecond ? secondToneStartHz : startHz;
            double f1 = inSecond ? secondToneEndHz : endHz;
            double freq = f0 + (f1 - f0) * t;
            phase += (2.0 * Math.PI * freq) / sampleRate;

            // Smooth attack (first 15%) + exponential decay for zero-pop tactile sound
            double attack = t < 0.15 ? (t / 0.15) : 1.0;
            double decay = Math.Pow(1.0 - t, 1.8);
            double sample = Math.Sin(phase) * amplitude * attack * decay;
            short pcm = (short)Math.Clamp(sample * 32767.0, short.MinValue, short.MaxValue);
            bw.Write(pcm);
        }

        return ms.ToArray();
    }
}
