using System.IO;
using System.Media;

namespace Capri.Desktop.Services;

/// <summary>
/// Synthesizes and plays a soft, non-blocking two-tone holographic HUD chime
/// (E5 -> B5 with gentle harmonic shimmer and exponential decay) for reminders and watchers.
/// Zero external audio files or third-party dependencies.
/// </summary>
public static class HudChimePlayer
{
    private const int SampleRate = 44_100;
    private static readonly Lazy<byte[]> ChimeWavBytes = new(BuildHolographicChimeWav);

    public static void PlayReminderChime()
    {
        try
        {
            var wav = ChimeWavBytes.Value;
            _ = Task.Run(() =>
            {
                try
                {
                    using var ms = new MemoryStream(wav, writable: false);
                    using var player = new SoundPlayer(ms);
                    player.PlaySync();
                }
                catch
                {
                }
            });
        }
        catch
        {
        }
    }

    private static byte[] BuildHolographicChimeWav()
    {
        const double durationSec = 0.44;
        int totalSamples = (int)(SampleRate * durationSec);
        short[] pcm = new short[totalSamples];

        // Note 1: E5 (659.25 Hz) at t=0.00s
        // Note 2: B5 (987.77 Hz) at t=0.11s (perfect fifth — warm, futuristic, calm)
        const double f1 = 659.25;
        const double f2 = 987.77;
        const double note2Start = 0.11;

        for (int i = 0; i < totalSamples; i++)
        {
            double t = i / (double)SampleRate;
            double sample = 0.0;

            // Note 1 envelope & harmonic tone
            if (t < 0.30)
            {
                double attack = Math.Min(1.0, t / 0.009);
                double decay = Math.Exp(-t * 11.5);
                double tone = Math.Sin(2.0 * Math.PI * f1 * t)
                    + 0.22 * Math.Sin(2.0 * Math.PI * (f1 * 2.0) * t) * Math.Exp(-t * 18.0);
                sample += tone * attack * decay * 0.20;
            }

            // Note 2 envelope & shimmer
            if (t >= note2Start)
            {
                double dt = t - note2Start;
                double attack = Math.Min(1.0, dt / 0.010);
                double decay = Math.Exp(-dt * 9.0);
                double tone = Math.Sin(2.0 * Math.PI * f2 * dt)
                    + 0.18 * Math.Sin(2.0 * Math.PI * (f2 * 2.0) * dt) * Math.Exp(-dt * 16.0);
                sample += tone * attack * decay * 0.22;
            }

            // Soft fade-out tail on last 15ms to guarantee zero click
            double remain = durationSec - t;
            if (remain < 0.015)
            {
                sample *= Math.Max(0.0, remain / 0.015);
            }

            double clamped = Math.Clamp(sample, -0.95, 0.95);
            pcm[i] = (short)(clamped * short.MaxValue);
        }

        return EncodePcm16MonoWav(pcm, SampleRate);
    }

    private static byte[] EncodePcm16MonoWav(short[] samples, int sampleRate)
    {
        int dataBytes = samples.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);

        bw.Write("fmt "u8);
        bw.Write(16);               // PCM chunk size
        bw.Write((short)1);         // PCM format
        bw.Write((short)1);         // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);   // Byte rate
        bw.Write((short)2);         // Block align
        bw.Write((short)16);        // Bits per sample

        bw.Write("data"u8);
        bw.Write(dataBytes);
        foreach (short s in samples)
        {
            bw.Write(s);
        }

        bw.Flush();
        return ms.ToArray();
    }
}
