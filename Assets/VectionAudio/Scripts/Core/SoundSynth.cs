using System;

namespace VectionAudio
{
    /// <summary>
    /// Synthèse des sons de la démo. Tout est calculé au démarrage, sans fichier audio :
    /// rien à importer, rien à télécharger. Chaque son est une boucle sans raccord audible.
    /// Les sons « repères » imitent des objets fixes de l'environnement (eau, cloches,
    /// oiseaux, horloge, moteur), comme dans les études de vection auditive.
    /// </summary>
    public static class SoundSynth
    {
        /// <summary>Niveau efficace visé pour chaque son (environ -23 dBFS).</summary>
        public const float TargetRms = 0.07f;
        const double LoopCrossfadeSec = 0.5;

        // ------------------------------------------------------------------ outils

        /// <summary>Crête maximale d'un son, pour garder de la marge quand plusieurs sons s'additionnent.</summary>
        public const float MaxPeak = 0.6f;

        /// <summary>Met le signal à un niveau efficace donné, puis limite les crêtes à MaxPeak.</summary>
        public static void NormalizeInPlace(float[] x, float rms)
        {
            float cur = Dsp.Rms(x, 0, x.Length);
            if (cur < 1e-9f) return;
            float g = rms / cur;
            for (int i = 0; i < x.Length; i++) x[i] *= g;
            float peak = Dsp.Peak(x);
            if (peak > MaxPeak)
            {
                float k = MaxPeak / peak;
                for (int i = 0; i < x.Length; i++) x[i] *= k;
            }
        }

        /// <summary>
        /// Transforme un signal continu de longueur n + x en boucle de longueur n :
        /// la fin (x échantillons après n) est fondue dans le début.
        /// </summary>
        static float[] CrossfadeLoop(float[] buf, int n, int x)
        {
            float[] o = new float[n];
            Array.Copy(buf, o, n);
            for (int i = 0; i < x && i < n; i++)
            {
                double u = (i + 0.5) / x;
                float fadeIn = (float)Math.Sin(u * Math.PI * 0.5);
                float fadeOut = (float)Math.Cos(u * Math.PI * 0.5);
                o[i] = buf[i] * fadeIn + buf[n + i] * fadeOut;
            }
            return o;
        }

        static int Wrap(int idx, int n)
        {
            idx %= n;
            return idx < 0 ? idx + n : idx;
        }

        /// <summary>Résonateur à deux pôles (fréquence, temps de décroissance en secondes).</summary>
        sealed class Resonator
        {
            readonly double c1, c2, g;
            double y1, y2;

            public Resonator(double freq, double decaySec, int sr)
            {
                double r = Math.Exp(-1.0 / (decaySec * sr));
                double w = Dsp.TwoPi * freq / sr;
                c1 = 2.0 * r * Math.Cos(w);
                c2 = -r * r;
                g = 1.0 - r;
            }

            public double Process(double x)
            {
                double y = g * x + c1 * y1 + c2 * y2;
                y2 = y1;
                y1 = y;
                return y;
            }
        }

        public static float[] Synthesize(SourceKind kind, int sr, double seconds, int seed)
        {
            switch (kind)
            {
                case SourceKind.Eau: return Water(sr, seconds, seed);
                case SourceKind.Cloches: return Bells(sr, seconds, seed);
                case SourceKind.Oiseaux: return Birds(sr, seconds, seed);
                case SourceKind.Horloge: return Clock(sr, seconds, seed);
                default: return Engine(sr, seconds, seed);
            }
        }

        // ------------------------------------------------------------------ eau

        /// <summary>Ruisseau ou fontaine : un lit de bruit filtré et des milliers de petites bulles.</summary>
        public static float[] Water(int sr, double seconds, int seed)
        {
            var rng = new FastRandom(seed);
            int n = (int)(seconds * sr);
            int x = (int)(LoopCrossfadeSec * sr);

            // 1) lit de bruit rose, filtré entre 300 et 5000 Hz, lentement modulé
            float[] bed = new float[n + x];
            var pink = new PinkNoise(seed + 11);
            float lp = 0f, hp = 0f;
            float cLp = Dsp.OnePoleCoef(5000.0, sr), cHp = Dsp.OnePoleCoef(300.0, sr);
            for (int i = 0; i < bed.Length; i++)
            {
                double t = (double)i / sr;
                float p = pink.Next();
                lp += cLp * (p - lp);
                hp += cHp * (lp - hp);
                double mod = 1.0 + 0.22 * Math.Sin(Dsp.TwoPi * 0.31 * t) + 0.15 * Math.Sin(Dsp.TwoPi * 0.83 * t + 1.3);
                bed[i] = (float)((lp - hp) * mod);
            }
            float[] bedLoop = CrossfadeLoop(bed, n, x);
            NormalizeInPlace(bedLoop, 1f);

            // 2) bulles : sinusoïdes amorties dont la hauteur monte un peu (modèle de Minnaert simplifié)
            float[] bubbles = new float[n];
            const double rate = 140.0;               // bulles par seconde
            double total = (double)n / sr;
            double tEvent = rng.Exponential(1.0 / rate);
            while (tEvent < total)
            {
                double f0 = 450.0 * Math.Pow(2.0, rng.Range(0.0, 3.0));            // 450 à 3600 Hz
                double tau = 0.010 * Math.Sqrt(450.0 / f0) * rng.Range(0.7, 1.3);   // les petites bulles durent moins
                double amp = Math.Pow(450.0 / f0, 0.3) * rng.Range(0.25, 1.0);
                double rise = rng.Range(0.05, 0.25);
                int start = (int)(tEvent * sr);
                int len = (int)(5.0 * tau * sr);
                double phase = 0.0;
                for (int k = 0; k < len; k++)
                {
                    double tt = (double)k / sr;
                    double f = f0 * (1.0 + rise * tt / tau);
                    phase += Dsp.TwoPi * f / sr;
                    double env = Math.Exp(-tt / tau) * (1.0 - Math.Exp(-tt / 0.0006));
                    bubbles[Wrap(start + k, n)] += (float)(amp * env * Math.Sin(phase));
                }
                tEvent += rng.Exponential(1.0 / rate);
            }
            NormalizeInPlace(bubbles, 1f);

            float[] o = new float[n];
            for (int i = 0; i < n; i++) o[i] = 0.75f * bubbles[i] + 0.55f * bedLoop[i];
            NormalizeInPlace(o, TargetRms);
            return o;
        }

        // ------------------------------------------------------------------ cloches

        // Cloche de Risset : rapport de fréquence, amplitude, durée relative, désaccord (Hz)
        static readonly double[] BellRatio = { 0.56, 0.56, 0.92, 0.92, 1.19, 1.70, 2.00, 2.74, 3.00, 3.76, 4.07 };
        static readonly double[] BellAmp = { 1.00, 0.67, 1.00, 1.80, 2.67, 1.67, 1.46, 1.33, 1.33, 1.00, 1.33 };
        static readonly double[] BellDur = { 1.00, 0.90, 0.65, 0.55, 0.325, 0.35, 0.25, 0.20, 0.15, 0.10, 0.075 };
        static readonly double[] BellDetune = { 0.0, 1.0, 0.0, 1.7, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 };

        /// <summary>Deux cloches qui sonnent en alternance (« ding... dong... »).</summary>
        public static float[] Bells(int sr, double seconds, int seed)
        {
            var rng = new FastRandom(seed);
            int n = (int)(seconds * sr);
            float[] o = new float[n];
            double total = (double)n / sr;
            double[] pitches = { 520.0, 440.0 };
            // nombre entier de cycles dans la boucle : le rythme reste régulier au bouclage
            int cycles = Math.Max(1, (int)Math.Round(total / 2.4));
            double period = total / cycles;
            for (int c = 0; c < cycles; c++)
            {
                for (int b = 0; b < 2; b++)
                {
                    double t0 = c * period + b * period * 0.5 + rng.Range(-0.03, 0.03);
                    double vel = Dsp.DbToGain((float)rng.Range(-2.0, 0.0));
                    AddBellStrike(o, n, sr, t0, pitches[b], 4.0, vel, rng);
                }
            }
            NormalizeInPlace(o, TargetRms);
            return o;
        }

        static void AddBellStrike(float[] o, int n, int sr, double t0, double f, double totalDur, double vel, FastRandom rng)
        {
            int start = (int)Math.Round(t0 * sr);
            int attack = Math.Max(1, (int)(0.0005 * sr));
            for (int p = 0; p < BellRatio.Length; p++)
            {
                double freq = f * BellRatio[p] + BellDetune[p];
                if (freq >= sr * 0.45) continue;
                double dur = BellDur[p] * totalDur;                       // durée jusqu'à -60 dB
                int len = Math.Min((int)(dur * sr), n);
                double r = Math.Exp(Math.Log(0.001) / (dur * sr));
                double w = Dsp.TwoPi * freq / sr;
                double a = BellAmp[p] * vel / 12.0;
                double ph = rng.Range(0.0, Dsp.TwoPi);
                // oscillateur amorti : y[k] = 2 r cos(w) y[k-1] - r² y[k-2]
                double c1 = 2.0 * r * Math.Cos(w), c2 = -r * r;
                double yPrev = a / r * Math.Sin(ph - w);   // y[-1]
                double y = a * Math.Sin(ph);               // y[0]
                for (int k = 0; k < len; k++)
                {
                    double env = k < attack ? (double)k / attack : 1.0;
                    o[Wrap(start + k, n)] += (float)(y * env);
                    double yNext = c1 * y + c2 * yPrev;
                    yPrev = y;
                    y = yNext;
                }
            }
            // petit bruit de frappe
            int clickLen = (int)(0.006 * sr);
            for (int k = 0; k < clickLen; k++)
            {
                double t = (double)k / sr;
                o[Wrap(start + k, n)] += (float)(0.12 * vel * Math.Exp(-t / 0.0012) * rng.Bipolar());
            }
        }

        // ------------------------------------------------------------------ oiseaux

        /// <summary>Deux oiseaux : des phrases de notes glissées et des trilles rapides.</summary>
        public static float[] Birds(int sr, double seconds, int seed)
        {
            var rng = new FastRandom(seed);
            int n = (int)(seconds * sr);
            float[] o = new float[n];
            double total = (double)n / sr;

            // oiseau A : phrases de 3 à 8 notes glissées
            double t = rng.Range(0.2, 1.0);
            while (t < total)
            {
                int notes = rng.RangeInt(3, 9);
                double baseF = rng.Range(2600.0, 4800.0);
                double tt = t;
                for (int k = 0; k < notes; k++)
                {
                    double dur = rng.Range(0.05, 0.13);
                    double f1 = baseF * Math.Pow(2.0, rng.Range(-0.3, 0.4));
                    double f2 = f1 * Math.Pow(2.0, rng.Range(-0.9, 0.5));
                    AddChirp(o, n, sr, tt, dur, f1, f2, rng.Range(0.5, 1.0), 0.03, rng.Range(25.0, 60.0));
                    tt += dur + rng.Range(0.02, 0.07);
                }
                t = tt + Math.Max(1.0, rng.Exponential(3.0));
            }

            // oiseau B : trilles de notes très courtes
            t = rng.Range(2.0, 5.0);
            while (t < total)
            {
                double trillDur = rng.Range(0.8, 1.6);
                double rate = rng.Range(14.0, 20.0);
                double f = rng.Range(3800.0, 5800.0);
                int count = (int)(trillDur * rate);
                for (int k = 0; k < count; k++)
                {
                    double fk = f * (1.0 - 0.08 * k / count);
                    AddChirp(o, n, sr, t + k / rate, 0.028, fk, fk * 1.12, 0.45, 0.0, 0.0);
                }
                t += trillDur + Math.Max(2.5, rng.Exponential(6.0));
            }
            NormalizeInPlace(o, TargetRms);
            return o;
        }

        static void AddChirp(float[] o, int n, int sr, double t0, double dur, double f1, double f2,
                             double amp, double vibDepth, double vibRate)
        {
            int start = (int)(t0 * sr);
            int len = Math.Max(2, (int)(dur * sr));
            double phase = 0.0;
            double ratio = f2 / f1;
            for (int k = 0; k < len; k++)
            {
                double u = (double)k / len;
                double vib = 1.0 + vibDepth * Math.Sin(Dsp.TwoPi * vibRate * k / sr);
                double f = f1 * Math.Pow(ratio, u) * vib;
                if (f > sr * 0.45) f = sr * 0.45;
                phase += Dsp.TwoPi * f / sr;
                double s = Math.Sin(Math.PI * u);
                double env = s * s;
                double v = amp * env * (Math.Sin(phase) + 0.18 * Math.Sin(2.0 * phase));
                o[Wrap(start + k, n)] += (float)v;
            }
        }

        // ------------------------------------------------------------------ horloge

        /// <summary>Horloge : « tic » et « tac » en alternance, deux fois par seconde. Très facile à localiser.</summary>
        public static float[] Clock(int sr, double seconds, int seed)
        {
            var rng = new FastRandom(seed);
            int n = (int)(seconds * sr);
            float[] o = new float[n];
            double total = (double)n / sr;
            int count = Math.Max(2, (int)Math.Round(total / 0.5));
            if (count % 2 == 1) count++;
            double step = total / count;
            double[] tic = { 2300.0, 4100.0, 6300.0 };
            double[] tac = { 1700.0, 3200.0, 5100.0 };
            for (int k = 0; k < count; k++)
            {
                double t0 = k * step + rng.Range(0.0, 0.003);
                bool isTic = k % 2 == 0;
                AddClick(o, n, sr, t0, isTic ? tic : tac, isTic ? 1.0 : 0.8, rng);
            }
            NormalizeInPlace(o, TargetRms);
            return o;
        }

        static void AddClick(float[] o, int n, int sr, double t0, double[] modes, double amp, FastRandom rng)
        {
            int start = (int)(t0 * sr);
            int len = (int)(0.08 * sr);
            double[] taus = { 0.016, 0.009, 0.005 };
            double[] amps = { 1.0, 0.6, 0.35 };
            for (int k = 0; k < len; k++)
            {
                double t = (double)k / sr;
                double s = 0.0;
                for (int m = 0; m < modes.Length; m++)
                {
                    if (modes[m] < sr * 0.45) s += amps[m] * Math.Exp(-t / taus[m]) * Math.Sin(Dsp.TwoPi * modes[m] * t);
                }
                s += 0.25 * Math.Exp(-t / 0.0008) * rng.Bipolar();               // impact
                s += 0.45 * Math.Exp(-t / 0.020) * Math.Sin(Dsp.TwoPi * 320.0 * t); // corps du boîtier
                double attack = 1.0 - Math.Exp(-t / 0.0004);
                o[Wrap(start + k, n)] += (float)(amp * attack * s);
            }
        }

        // ------------------------------------------------------------------ moteur

        /// <summary>Moteur au ralenti : explosions régulières filtrées par l'échappement, plus un bruit mécanique.</summary>
        public static float[] Engine(int sr, double seconds, int seed)
        {
            var rng = new FastRandom(seed);
            int n = (int)(seconds * sr);
            int x = (int)(LoopCrossfadeSec * sr);
            float[] b = new float[n + x];
            var pink = new PinkNoise(seed + 5);
            var r1 = new Resonator(95.0, 0.040, sr);
            var r2 = new Resonator(190.0, 0.025, sr);
            var r3 = new Resonator(420.0, 0.012, sr);
            float nLp = 0f, nHp = 0f;
            float cNLp = Dsp.OnePoleCoef(3500.0, sr), cNHp = Dsp.OnePoleCoef(900.0, sr);
            float outLp = 0f, cOut = Dsp.OnePoleCoef(2500.0, sr);
            double cycle = 0.0;          // phase des explosions (en cycles)
            double humPhase = 0.0;
            double burst = 0.0;          // enveloppe de l'explosion en cours
            double jitter = 1.0;
            for (int i = 0; i < b.Length; i++)
            {
                double t = (double)i / sr;
                double f = 27.0 * (1.0 + 0.03 * Math.Sin(Dsp.TwoPi * 0.15 * t) + 0.01 * Math.Sin(Dsp.TwoPi * 0.9 * t)) * jitter;
                cycle += f / sr;
                double impulse = 0.0;
                if (cycle >= 1.0)
                {
                    cycle -= 1.0;
                    impulse = rng.Range(0.8, 1.2);
                    burst = impulse;
                    jitter = 1.0 + rng.Range(-0.015, 0.015);
                }
                burst *= Math.Exp(-1.0 / (0.004 * sr));
                double excite = impulse * 8.0 + burst * rng.Bipolar();
                double exhaust = r1.Process(excite) * 1.0 + r2.Process(excite) * 0.6 + r3.Process(excite) * 0.3;
                humPhase += Dsp.TwoPi * f / sr;
                double hum = 0.0;
                for (int k = 1; k <= 6; k++) hum += Math.Sin(k * humPhase) / k;
                float p = pink.Next();
                nLp += cNLp * (p - nLp);
                nHp += cNHp * (nLp - nHp);
                double mech = (nLp - nHp) * (0.4 + burst);
                double s = exhaust * 2.0 + hum * 0.04 + mech * 0.25;
                outLp += cOut * ((float)s - outLp);
                b[i] = outLp;
            }
            float[] o = CrossfadeLoop(b, n, x);
            NormalizeInPlace(o, TargetRms);
            return o;
        }

        // ------------------------------------------------------------------ sons ponctuels

        /// <summary>Bip d'annonce (800 Hz, 150 ms), comme dans Bao et al. (2026).</summary>
        public static float[] Beep(int sr, double freq, double dur)
        {
            int len = Math.Max(1, (int)(dur * sr));
            float[] o = new float[len];
            int ramp = Math.Max(1, (int)(0.01 * sr));
            for (int k = 0; k < len; k++)
            {
                double env = 1.0;
                if (k < ramp) env = Dsp.RaisedCos01((double)k / ramp);
                else if (k > len - 1 - ramp) env = Dsp.RaisedCos01((double)(len - 1 - k) / ramp);
                o[k] = (float)(env * Math.Sin(Dsp.TwoPi * freq * k / sr));
            }
            NormalizeInPlace(o, TargetRms * 1.4f);
            return o;
        }

        /// <summary>Petit carillon à deux notes qui invite à donner la cote de malaise (FMS).</summary>
        public static float[] Chime(int sr)
        {
            double[] notes = { 659.25, 880.0 };
            double noteDur = 0.6, gap = 0.22;
            int len = (int)((gap + noteDur * 2.0) * sr);
            float[] o = new float[len];
            for (int nIdx = 0; nIdx < notes.Length; nIdx++)
            {
                int start = (int)(nIdx * gap * sr);
                int noteLen = (int)(noteDur * 1.5 * sr);
                for (int k = 0; k < noteLen && start + k < len; k++)
                {
                    double t = (double)k / sr;
                    double env = Math.Exp(-t / 0.18) * (1.0 - Math.Exp(-t / 0.004));
                    double f = notes[nIdx];
                    double s = Math.Sin(Dsp.TwoPi * f * t) + 0.3 * Math.Sin(Dsp.TwoPi * 2.0 * f * t) + 0.1 * Math.Sin(Dsp.TwoPi * 3.0 * f * t);
                    o[start + k] += (float)(env * s);
                }
            }
            // fondu final pour éviter tout clic
            int tail = (int)(0.05 * sr);
            for (int k = 0; k < tail; k++) o[len - 1 - k] *= (float)k / tail;
            float peak = Dsp.Peak(o);
            if (peak > 0f)
            {
                float g = 0.25f / peak;
                for (int i = 0; i < len; i++) o[i] *= g;
            }
            return o;
        }
    }
}
