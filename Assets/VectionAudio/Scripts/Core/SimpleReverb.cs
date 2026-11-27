using System;

namespace VectionAudio
{
    /// <summary>
    /// Petite réverbération de pièce (structure « Freeverb » : filtres en peigne puis passe-tout).
    /// Une légère réverbération aide à percevoir les sons à l'extérieur de la tête.
    /// </summary>
    public sealed class SimpleReverb
    {
        sealed class Comb
        {
            readonly float[] buf;
            int idx;
            float store;
            public float Feedback, Damp;

            public Comb(int size) { buf = new float[Math.Max(1, size)]; }

            public float Process(float x)
            {
                float y = buf[idx];
                store = y * (1f - Damp) + store * Damp;
                if (store > -1e-20f && store < 1e-20f) store = 0f;
                buf[idx] = x + store * Feedback;
                if (++idx >= buf.Length) idx = 0;
                return y;
            }
        }

        sealed class Allpass
        {
            readonly float[] buf;
            int idx;

            public Allpass(int size) { buf = new float[Math.Max(1, size)]; }

            public float Process(float x)
            {
                float b = buf[idx];
                float y = b - x;
                float v = x + b * 0.5f;
                if (v > -1e-20f && v < 1e-20f) v = 0f;
                buf[idx] = v;
                if (++idx >= buf.Length) idx = 0;
                return y;
            }
        }

        static readonly int[] CombTuning = { 1116, 1188, 1277, 1356, 1422, 1491 };
        static readonly int[] AllpassTuning = { 556, 441, 341, 225 };
        const int StereoSpread = 23;
        const float InputGain = 0.015f;
        // Avec Wet = 1, la queue a à peu près le même niveau efficace que le son direct (mesuré : 0,267 sans correction).
        const float OutputNorm = 3.55f;

        readonly Comb[] combL, combR;
        readonly Allpass[] apL, apR;

        /// <summary>Quantité de réverbération (0 = aucune, 1 = autant que le son direct).</summary>
        public float Wet;

        public SimpleReverb(int sampleRate, float roomSize, float damping)
        {
            double scale = sampleRate / 44100.0;
            combL = new Comb[CombTuning.Length];
            combR = new Comb[CombTuning.Length];
            for (int i = 0; i < CombTuning.Length; i++)
            {
                combL[i] = new Comb((int)(CombTuning[i] * scale));
                combR[i] = new Comb((int)((CombTuning[i] + StereoSpread) * scale));
                combL[i].Feedback = combR[i].Feedback = roomSize * 0.28f + 0.7f;
                combL[i].Damp = combR[i].Damp = damping * 0.4f;
            }
            apL = new Allpass[AllpassTuning.Length];
            apR = new Allpass[AllpassTuning.Length];
            for (int i = 0; i < AllpassTuning.Length; i++)
            {
                apL[i] = new Allpass((int)(AllpassTuning[i] * scale));
                apR[i] = new Allpass((int)((AllpassTuning[i] + StereoSpread) * scale));
            }
        }

        /// <summary>Ajoute la réverbération de « input » dans L et R.</summary>
        public void Process(float[] input, float[] left, float[] right, int n)
        {
            if (Wet <= 0f) return;
            float g = Wet * OutputNorm;
            for (int i = 0; i < n; i++)
            {
                float x = input[i] * InputGain;
                float l = 0f, r = 0f;
                for (int c = 0; c < combL.Length; c++)
                {
                    l += combL[c].Process(x);
                    r += combR[c].Process(x);
                }
                for (int a = 0; a < apL.Length; a++)
                {
                    l = apL[a].Process(l);
                    r = apR[a].Process(r);
                }
                left[i] += l * g;
                right[i] += r * g;
            }
        }
    }
}
