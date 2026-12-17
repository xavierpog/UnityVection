using System;

namespace VectionAudio
{
    /// <summary>
    /// Banque de sons de la démo, préparée une seule fois au démarrage.
    /// Tous les sons sont synthétisés : aucun fichier audio à importer.
    /// </summary>
    public sealed class SoundBank
    {
        public const double LoopSeconds = 40.0;
        public static readonly string[] FileNames = { "eau", "cloches", "oiseaux", "horloge", "moteur" };

        public readonly int SampleRate;
        readonly float[][] loops = new float[FileNames.Length][];

        public float[] Beep { get; private set; }
        public float[] Chime { get; private set; }

        SoundBank(int sampleRate) { SampleRate = sampleRate; }

        public float[] Get(SourceKind kind) { return loops[(int)kind]; }

        /// <param name="progress">Avancement de 0 à 1 (peut être null). Appelé sur le fil de calcul.</param>
        public static SoundBank Build(int sampleRate, Action<float> progress)
        {
            var bank = new SoundBank(sampleRate);
            int steps = FileNames.Length + 1;
            for (int i = 0; i < FileNames.Length; i++)
            {
                bank.loops[i] = SoundSynth.Synthesize((SourceKind)i, sampleRate, LoopSeconds, 100 + 17 * i);
                if (progress != null) progress((i + 1f) / steps);
            }
            bank.Beep = SoundSynth.Beep(sampleRate, 800.0, 0.15);
            bank.Chime = SoundSynth.Chime(sampleRate);
            if (progress != null) progress(1f);
            return bank;
        }
    }
}
