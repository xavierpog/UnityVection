using System;
using System.IO;
using System.Text;

namespace VectionAudio
{
    /// <summary>
    /// Lecture et écriture de fichiers WAV avec System.IO seulement
    /// (aucun importateur Unity, aucun accès réseau).
    /// </summary>
    public static class WavIO
    {
        static string Ascii(byte[] b, int offset, int count)
        {
            return Encoding.ASCII.GetString(b, offset, count);
        }

        /// <summary>
        /// Lit un WAV PCM (8, 16, 24 ou 32 bits) ou flottant 32 bits, le mélange en mono
        /// et le rééchantillonne à la fréquence demandée.
        /// </summary>
        public static float[] ReadMono(string path, int targetRate)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 44 || Ascii(bytes, 0, 4) != "RIFF" || Ascii(bytes, 8, 4) != "WAVE")
                throw new InvalidDataException("Ce n'est pas un fichier WAV : " + path);

            int pos = 12;
            int format = 0, channels = 0, rate = 0, bits = 0;
            int dataStart = -1, dataLen = 0;
            while (pos + 8 <= bytes.Length)
            {
                string id = Ascii(bytes, pos, 4);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                int body = pos + 8;
                if (size < 0 || body + size > bytes.Length) size = bytes.Length - body;
                if (id == "fmt " && size >= 16)
                {
                    format = BitConverter.ToUInt16(bytes, body);
                    channels = BitConverter.ToUInt16(bytes, body + 2);
                    rate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToUInt16(bytes, body + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(bytes, body + 24);
                }
                else if (id == "data")
                {
                    dataStart = body;
                    dataLen = size;
                    break;
                }
                pos = body + size + (size & 1);
            }

            bool okFormat = (format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32))
                            || (format == 3 && bits == 32);
            if (dataStart < 0 || channels <= 0 || rate <= 0 || !okFormat)
                throw new InvalidDataException("Format WAV non pris en charge (utilisez du PCM 16 bits) : " + path);

            int bytesPerSample = bits / 8;
            int frames = dataLen / (bytesPerSample * channels);
            float[] mono = new float[frames];
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                int o = dataStart + f * bytesPerSample * channels;
                for (int c = 0; c < channels; c++) sum += ReadSample(bytes, o + c * bytesPerSample, bits, format);
                mono[f] = sum / channels;
            }
            return rate == targetRate ? mono : Resample(mono, rate, targetRate);
        }

        static float ReadSample(byte[] b, int o, int bits, int format)
        {
            if (format == 3) return BitConverter.ToSingle(b, o);
            switch (bits)
            {
                case 8: return (b[o] - 128) / 128f;
                case 16: return BitConverter.ToInt16(b, o) / 32768f;
                case 24:
                    int v = b[o] | (b[o + 1] << 8) | ((sbyte)b[o + 2] << 16);
                    return v / 8388608f;
                default: return BitConverter.ToInt32(b, o) / 2147483648f;
            }
        }

        /// <summary>Rééchantillonnage par interpolation linéaire (suffisant pour des sons d'ambiance).</summary>
        public static float[] Resample(float[] x, int fromRate, int toRate)
        {
            if (x.Length == 0 || fromRate == toRate) return x;
            int n = (int)((long)x.Length * toRate / fromRate);
            float[] y = new float[Math.Max(1, n)];
            double step = (double)fromRate / toRate;
            for (int i = 0; i < y.Length; i++)
            {
                double p = i * step;
                int i0 = (int)p;
                float frac = (float)(p - i0);
                float a = x[Math.Min(i0, x.Length - 1)];
                float b = x[Math.Min(i0 + 1, x.Length - 1)];
                y[i] = a + (b - a) * frac;
            }
            return y;
        }

        /// <summary>Écrit un WAV stéréo 16 bits (utilisé pour exporter des aperçus).</summary>
        public static void WriteStereo16(string path, float[] left, float[] right, int rate)
        {
            int frames = Math.Min(left.Length, right.Length);
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                int dataBytes = frames * 4;
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataBytes);
                w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)2);
                w.Write(rate);
                w.Write(rate * 4);
                w.Write((short)4);
                w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(dataBytes);
                for (int i = 0; i < frames; i++)
                {
                    w.Write(ToInt16(left[i]));
                    w.Write(ToInt16(right[i]));
                }
            }
        }

        static short ToInt16(float v)
        {
            if (v > 1f) v = 1f;
            else if (v < -1f) v = -1f;
            return (short)Math.Round(v * 32767f);
        }
    }
}
