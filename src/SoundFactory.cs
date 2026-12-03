using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace YandexGamesGuard
{
    /// <summary>
    /// Generates the alarm WAV at runtime and speaks through SAPI when it is available.
    /// Keeping the audio synthetic means the guard is a single file with no assets.
    /// </summary>
    internal static class SoundFactory
    {
        private static string _cachedPath;
        private static readonly object Sync = new object();

        /// <summary>Builds (once) a looping two tone siren in the temp folder.</summary>
        public static string EnsureAlarmWav()
        {
            lock (Sync)
            {
                if (!string.IsNullOrEmpty(_cachedPath) && File.Exists(_cachedPath))
                    return _cachedPath;

                try
                {
                    string path = Path.Combine(Path.GetTempPath(), "yandex-games-guard-alarm.wav");
                    WriteSiren(path);
                    _cachedPath = path;
                    return path;
                }
                catch
                {
                    return null;
                }
            }
        }

        private static void WriteSiren(string path)
        {
            const int rate = 22050;
            const double seconds = 2.0;
            int samples = (int)(rate * seconds);

            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.ASCII, true))
                {
                    int dataLength = samples * 2;
                    writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                    writer.Write(36 + dataLength);
                    writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                    writer.Write(16);
                    writer.Write((short)1);          // PCM
                    writer.Write((short)1);          // mono
                    writer.Write(rate);
                    writer.Write(rate * 2);          // byte rate
                    writer.Write((short)2);          // block align
                    writer.Write((short)16);         // bits per sample
                    writer.Write(Encoding.ASCII.GetBytes("data"));
                    writer.Write(dataLength);

                    for (int i = 0; i < samples; i++)
                    {
                        double t = (double)i / rate;
                        // Warble between 750 and 1250 Hz, six times a second.
                        double freq = 1000.0 + 250.0 * Math.Sin(2 * Math.PI * 3.0 * t);
                        double sine = Math.Sin(2 * Math.PI * freq * t);
                        // Square-ish wave = much more irritating than a sine.
                        double wave = Math.Sign(sine) * 0.55 + sine * 0.45;

                        // Hard on/off gating at 4 Hz for the "alarm" feel.
                        double gate = (t * 4.0) % 1.0 < 0.72 ? 1.0 : 0.15;

                        double envelope = 1.0;
                        if (t < 0.02) envelope = t / 0.02;
                        if (t > seconds - 0.02) envelope = (seconds - t) / 0.02;

                        short value = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue,
                            wave * gate * envelope * 26000.0));
                        writer.Write(value);
                    }
                }

                File.WriteAllBytes(path, stream.ToArray());
            }
        }

        /// <summary>Speaks a phrase through SAPI in a background thread. Never throws.</summary>
        public static void Speak(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            try
            {
                var thread = new Thread(delegate()
                {
                    object voice = null;
                    try
                    {
                        Type type = Type.GetTypeFromProgID("SAPI.SpVoice");
                        if (type == null)
                            return;
                        voice = Activator.CreateInstance(type);
                        if (voice == null)
                            return;

                        dynamic dyn = voice;
                        dyn.Volume = 100;
                        dyn.Rate = 3;
                        dyn.Speak(text, 1);   // 1 = async
                    }
                    catch
                    {
                    }
                    finally
                    {
                        try
                        {
                            if (voice != null && Marshal.IsComObject(voice))
                                Marshal.ReleaseComObject(voice);
                        }
                        catch
                        {
                        }
                    }
                });
                thread.IsBackground = true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            catch
            {
            }
        }
    }
}
