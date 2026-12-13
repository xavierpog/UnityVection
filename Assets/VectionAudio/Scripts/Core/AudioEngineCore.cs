using System;
using System.Threading;

namespace VectionAudio
{
    /// <summary>
    /// Mélangeur final, appelé sur le fil audio : essai en cours, carillon FMS, bruit de test,
    /// volume général, limiteur de sécurité, puis écriture dans le tampon de sortie.
    /// Le fil principal ne fait qu'envoyer des commandes (Play, StopAll, PlayChime, TestSound).
    /// </summary>
    public sealed class AudioEngineCore
    {
        const float LimiterThreshold = 0.89f;          // -1 dBFS
        const float TestNoiseRms = SoundSynth.TargetRms * 1.4f;
        const float PinkRms = 0.1946f;                 // niveau efficace mesuré de PinkNoise

        public readonly int SampleRate;

        StimulusRenderer pending;
        StimulusRenderer current;
        StimulusRenderer previous;
        volatile float masterTarget = 0.5f;
        float masterCurrent = 0.5f;
        int chimeRequests;
        int chimePos = -1;
        readonly float[] chime;
        volatile bool testOn;
        float testEnv;
        readonly float testSmooth;
        readonly PinkNoise testNoise = new PinkNoise(4242);
        float[] bufL = new float[4096], bufR = new float[4096];
        float limGain = 1f;
        readonly float limRelease;
        long callbacks;

        public AudioEngineCore(int sampleRate, float[] chimeSound)
        {
            SampleRate = sampleRate;
            chime = chimeSound;
            limRelease = 1f - (float)Math.Exp(-1.0 / (0.05 * sampleRate));
            testSmooth = 1f - (float)Math.Exp(-1.0 / (0.03 * sampleRate));
        }

        /// <summary>Volume général (gain linéaire, 0 à 1).</summary>
        public float MasterGain
        {
            get { return masterTarget; }
            set { masterTarget = Dsp.Clamp(value, 0f, 1f); }
        }

        public bool TestSound
        {
            get { return testOn; }
            set { testOn = value; }
        }

        /// <summary>Nombre d'appels reçus du système audio (pour vérifier que le son sort bien).</summary>
        public long Callbacks { get { return Interlocked.Read(ref callbacks); } }

        /// <summary>Démarre un essai (l'essai précédent, s'il joue encore, s'éteint en fondu).</summary>
        public void Play(StimulusRenderer renderer)
        {
            StimulusRenderer old = Interlocked.Exchange(ref pending, renderer);
            if (old != null) old.RequestStop();
        }

        /// <summary>Arrête en fondu tout ce qui joue.</summary>
        public void StopAll()
        {
            StimulusRenderer p = Interlocked.Exchange(ref pending, null);
            if (p != null) p.RequestStop();
            StimulusRenderer c = Volatile.Read(ref current);
            if (c != null) c.RequestStop();
        }

        public void PlayChime() { Interlocked.Increment(ref chimeRequests); }

        /// <summary>Appelé par Unity sur le fil audio (OnAudioFilterRead) ou par les tests hors ligne.</summary>
        public void Process(float[] data, int channels)
        {
            if (channels <= 0 || data == null) return;
            int frames = data.Length / channels;
            if (bufL.Length < frames)
            {
                bufL = new float[frames];
                bufR = new float[frames];
            }
            Array.Clear(bufL, 0, frames);
            Array.Clear(bufR, 0, frames);

            StimulusRenderer next = Interlocked.Exchange(ref pending, null);
            if (next != null)
            {
                StimulusRenderer c0 = Volatile.Read(ref current);
                if (c0 != null && !c0.Finished)
                {
                    c0.RequestStop();
                    if (previous == null || previous.Finished) previous = c0;
                }
                Volatile.Write(ref current, next);
            }

            StimulusRenderer cur = Volatile.Read(ref current);
            if (cur != null)
            {
                cur.Render(bufL, bufR, frames);
                if (cur.Finished) Volatile.Write(ref current, null);
            }
            if (previous != null)
            {
                previous.Render(bufL, bufR, frames);
                if (previous.Finished) previous = null;
            }

            // carillon d'invitation à la cote FMS
            if (Interlocked.Exchange(ref chimeRequests, 0) > 0 && chime != null) chimePos = 0;
            if (chimePos >= 0 && chime != null)
            {
                for (int f = 0; f < frames; f++)
                {
                    if (chimePos >= chime.Length) { chimePos = -1; break; }
                    float v = chime[chimePos++];
                    bufL[f] += v;
                    bufR[f] += v;
                }
            }

            // bruit rose de test (réglage du volume)
            if (testOn || testEnv > 1e-4f)
            {
                float target = testOn ? 1f : 0f;
                float g = TestNoiseRms / PinkRms;
                for (int f = 0; f < frames; f++)
                {
                    testEnv += (target - testEnv) * testSmooth;
                    float v = testNoise.Next() * g * testEnv;
                    bufL[f] += v;
                    bufR[f] += v;
                }
            }

            // volume général (rampe sur le bloc), limiteur, écriture entrelacée
            float g1 = masterTarget;
            float g0 = masterCurrent;
            float inv = 1f / Math.Max(1, frames);
            for (int f = 0; f < frames; f++)
            {
                float g = g0 + (g1 - g0) * (f + 1) * inv;
                float l = bufL[f] * g;
                float r = bufR[f] * g;
                float peak = Math.Max(Math.Abs(l), Math.Abs(r));
                float need = peak > LimiterThreshold ? LimiterThreshold / peak : 1f;
                if (need < limGain) limGain = need;
                else limGain += (1f - limGain) * limRelease;
                l = Dsp.Clamp(l * limGain, -1f, 1f);
                r = Dsp.Clamp(r * limGain, -1f, 1f);
                if (channels == 1)
                {
                    data[f] = 0.5f * (l + r);
                }
                else
                {
                    int o = f * channels;
                    data[o] = l;
                    data[o + 1] = r;
                    for (int c = 2; c < channels; c++) data[o + c] = 0f;
                }
            }
            masterCurrent = g1;
            Interlocked.Increment(ref callbacks);
        }
    }
}
