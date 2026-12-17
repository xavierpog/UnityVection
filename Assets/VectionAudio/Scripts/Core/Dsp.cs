using System;

namespace VectionAudio
{
    /// <summary>
    /// Petits outils de traitement du signal. Aucun lien avec Unity :
    /// ce code peut être compilé et testé hors de l'éditeur.
    /// </summary>
    public static class Dsp
    {
        public const double TwoPi = Math.PI * 2.0;
        public const double DegToRad = Math.PI / 180.0;

        public static float DbToGain(float db) { return (float)Math.Pow(10.0, db / 20.0); }

        public static float Clamp(float x, float lo, float hi) { return x < lo ? lo : (x > hi ? hi : x); }

        public static double Clamp(double x, double lo, double hi) { return x < lo ? lo : (x > hi ? hi : x); }

        /// <summary>Ramène un angle en degrés dans l'intervalle ]-180, 180].</summary>
        public static double WrapDeg(double a)
        {
            a %= 360.0;
            if (a > 180.0) a -= 360.0;
            else if (a <= -180.0) a += 360.0;
            return a;
        }

        /// <summary>Ramène un angle en radians dans l'intervalle ]-pi, pi].</summary>
        public static double WrapRad(double a)
        {
            a %= TwoPi;
            if (a > Math.PI) a -= TwoPi;
            else if (a <= -Math.PI) a += TwoPi;
            return a;
        }

        /// <summary>Coefficient d'un filtre passe-bas à un pôle (y += c * (x - y)).</summary>
        public static float OnePoleCoef(double cutoffHz, int sampleRate)
        {
            return (float)(1.0 - Math.Exp(-TwoPi * cutoffHz / sampleRate));
        }

        /// <summary>Rampe en cosinus surélevé, de 0 (x = 0) à 1 (x = 1).</summary>
        public static double RaisedCos01(double x)
        {
            x = Clamp(x, 0.0, 1.0);
            return 0.5 - 0.5 * Math.Cos(Math.PI * x);
        }

        /// <summary>Transition douce de 0 (x = a) à 1 (x = b).</summary>
        public static double SmoothStep(double a, double b, double x)
        {
            double t = Clamp((x - a) / (b - a), 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// Intégrale de la rampe RaisedCos01(t / ramp) entre 0 et t.
        /// Donne la distance parcourue (ou l'angle tourné) quand la vitesse
        /// monte en douceur de 0 à 1 pendant « ramp » secondes, puis reste à 1.
        /// </summary>
        public static double RampIntegral(double t, double ramp)
        {
            if (t <= 0.0) return 0.0;
            if (ramp <= 1e-6) return t;
            if (t < ramp) return 0.5 * t - ramp / (2.0 * Math.PI) * Math.Sin(Math.PI * t / ramp);
            return 0.5 * ramp + (t - ramp);
        }

        /// <summary>Forme d'un virage : fraction de l'angle total parcourue (0 à 1) à la phase u (0 à 1).</summary>
        public static double TurnShape(double u)
        {
            u = Clamp(u, 0.0, 1.0);
            return u - Math.Sin(TwoPi * u) / TwoPi;
        }

        public static float Rms(float[] x, int start, int count)
        {
            if (count <= 0) return 0f;
            double s = 0.0;
            for (int i = start; i < start + count; i++) s += (double)x[i] * x[i];
            return (float)Math.Sqrt(s / count);
        }

        public static float Peak(float[] x)
        {
            float p = 0f;
            for (int i = 0; i < x.Length; i++)
            {
                float a = Math.Abs(x[i]);
                if (a > p) p = a;
            }
            return p;
        }
    }

    /// <summary>Générateur pseudo-aléatoire rapide et reproductible (xorshift 32 bits).</summary>
    public sealed class FastRandom
    {
        uint state;

        public FastRandom(int seed)
        {
            state = (uint)seed ^ 0x9E3779B9u;
            if (state == 0) state = 0x6C078965u;
            for (int i = 0; i < 8; i++) NextUInt();
        }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return x;
        }

        /// <summary>Nombre dans [0, 1).</summary>
        public double NextDouble() { return (NextUInt() >> 8) * (1.0 / 16777216.0); }

        public double Range(double lo, double hi) { return lo + (hi - lo) * NextDouble(); }

        /// <summary>Entier dans [lo, hiExclusive).</summary>
        public int RangeInt(int lo, int hiExclusive)
        {
            int v = lo + (int)(NextDouble() * (hiExclusive - lo));
            return v >= hiExclusive ? hiExclusive - 1 : v;
        }

        /// <summary>Bruit blanc uniforme dans [-1, 1).</summary>
        public float Bipolar() { return (float)(NextDouble() * 2.0 - 1.0); }

        /// <summary>Intervalle aléatoire de loi exponentielle (processus de Poisson).</summary>
        public double Exponential(double mean) { return -mean * Math.Log(1.0 - NextDouble()); }
    }

    /// <summary>Bruit rose (filtre de Paul Kellet). Valeurs d'environ ±1 au maximum.</summary>
    public sealed class PinkNoise
    {
        readonly FastRandom rng;
        float b0, b1, b2, b3, b4, b5, b6;

        public PinkNoise(int seed) { rng = new FastRandom(seed); }

        public float Next()
        {
            float white = rng.Bipolar();
            b0 = 0.99886f * b0 + white * 0.0555179f;
            b1 = 0.99332f * b1 + white * 0.0750759f;
            b2 = 0.96900f * b2 + white * 0.1538520f;
            b3 = 0.86650f * b3 + white * 0.3104856f;
            b4 = 0.55000f * b4 + white * 0.5329522f;
            b5 = -0.7616f * b5 - white * 0.0168980f;
            float pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362f;
            b6 = white * 0.115926f;
            return pink * 0.11f;
        }
    }
}
