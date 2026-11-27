using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Threading;

namespace VectionAudio
{
    /// <summary>
    /// Joue un essai : appelle le programme de la méthode, rend chaque source au casque,
    /// ajoute la réverbération et applique les fondus d'entrée et de sortie.
    /// Render() est appelé sur le fil audio. Les événements (bips, virages, fin) sont placés
    /// dans une file que le fil principal vide pour les écrire dans le fichier de résultats.
    /// </summary>
    public sealed class StimulusRenderer
    {
        public const double FadeInSec = 2.0;
        public const double FadeOutSec = 2.0;
        const double TailSec = 1.5;
        const int ControlBlock = 32;   // les positions sont recalculées tous les 32 échantillons (< 1 ms)

        public readonly StimulusSettings Settings;
        public readonly ConcurrentQueue<StimEvent> Events = new ConcurrentQueue<StimEvent>();

        readonly StimulusProgram program;
        readonly SimpleReverb reverb;
        readonly int sr;
        readonly long endSample, fadeInSamples, fadeOutSamples, tailSamples;
        long sample;
        long sampleShared;
        long stopSample = -1;
        volatile bool stopRequested;
        volatile bool finished;
        float[] bufL = new float[0], bufR = new float[0], bufS = new float[0];

        public StimulusRenderer(StimulusSettings settings, SoundBank bank)
        {
            Settings = settings.Clone();
            sr = bank.SampleRate;
            program = StimulusFactory.Create(Settings, bank, Push);
            reverb = new SimpleReverb(sr, 0.45f, 0.5f);
            reverb.Wet = program.UsesReverb ? Math.Max(0f, Settings.ReverbAmount) : 0f;
            endSample = (long)(Math.Max(1.0, Settings.DurationSec) * sr);
            fadeInSamples = (long)(FadeInSec * sr);
            fadeOutSamples = (long)(FadeOutSec * sr);
            tailSamples = (long)(TailSec * sr);
        }

        public StimulusProgram Program { get { return program; } }
        public int SampleRate { get { return sr; } }
        public bool Finished { get { return finished; } }
        public bool StopRequested { get { return stopRequested; } }

        /// <summary>Temps écoulé selon l'horloge audio (secondes).</summary>
        public double TimeSec { get { return Interlocked.Read(ref sampleShared) / (double)sr; } }

        public void RequestStop() { stopRequested = true; }

        void Push(double t, string type, string detail)
        {
            Events.Enqueue(new StimEvent(t, type, detail));
        }

        long SoundEndSample()
        {
            return stopSample >= 0 ? Math.Min(stopSample + fadeOutSamples, endSample) : endSample;
        }

        float Envelope(long s)
        {
            double e = 1.0;
            if (s < fadeInSamples) e = Dsp.RaisedCos01((double)s / fadeInSamples);
            long untilEnd = endSample - s;
            if (untilEnd < fadeOutSamples) e = Math.Min(e, Dsp.RaisedCos01((double)untilEnd / fadeOutSamples));
            if (stopSample >= 0)
            {
                long untilStop = stopSample + fadeOutSamples - s;
                e = Math.Min(e, Dsp.RaisedCos01((double)untilStop / fadeOutSamples));
            }
            return (float)e;
        }

        /// <summary>Ajoute n échantillons de l'essai dans left et right.</summary>
        public void Render(float[] left, float[] right, int n)
        {
            if (finished || n <= 0) return;
            if (bufL.Length < n)
            {
                bufL = new float[n];
                bufR = new float[n];
                bufS = new float[n];
            }
            Array.Clear(bufL, 0, n);
            Array.Clear(bufR, 0, n);
            Array.Clear(bufS, 0, n);

            if (stopRequested && stopSample < 0)
            {
                stopSample = sample;
                Push(sample / (double)sr, "arret", "fondu_s=" + FadeOutSec.ToString(CultureInfo.InvariantCulture));
            }

            long soundEnd = SoundEndSample();
            int i = 0;
            while (i < n)
            {
                int blk = Math.Min(ControlBlock, n - i);
                // après la fin du son, seule la queue de réverbération continue (et plus aucun événement)
                if (sample < soundEnd)
                {
                    program.Control((sample + blk) / (double)sr);
                    for (int v = 0; v < program.Voices.Count; v++)
                    {
                        BinauralVoice voice = program.Voices[v];
                        voice.UpdateGeometry(program.ListenerX, program.ListenerZ, program.ListenerYawDeg, Settings.Output);
                        voice.Render(bufL, bufR, bufS, i, blk);
                    }
                    program.RenderDiotic(bufL, bufR, i, blk);
                    for (int k = 0; k < blk; k++)
                    {
                        float e = Envelope(sample + k + 1);
                        bufL[i + k] *= e;
                        bufR[i + k] *= e;
                        bufS[i + k] *= e;
                    }
                }
                sample += blk;
                i += blk;
            }
            reverb.Process(bufS, bufL, bufR, n);
            for (int k = 0; k < n; k++)
            {
                left[k] += bufL[k];
                right[k] += bufR[k];
            }
            Interlocked.Exchange(ref sampleShared, sample);

            if (sample >= soundEnd + tailSamples)
            {
                Push(soundEnd / (double)sr, "fin", stopSample >= 0 ? "arret" : "duree_complete");
                finished = true;
            }
        }
    }
}
