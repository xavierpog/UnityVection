using System;
using System.IO;
using System.Text;

namespace VectionAudio
{
    /// <summary>
    /// Banque de sons de la démo, préparée une seule fois au démarrage.
    /// Par défaut, tous les sons sont synthétisés. Si un fichier WAV portant le même nom
    /// se trouve dans le dossier StreamingAssets/Sons (ex. « oiseaux.wav »), il remplace
    /// le son synthétisé, sans rien changer au code.
    /// </summary>
    public sealed class SoundBank
    {
        public const double LoopSeconds = 40.0;
        public static readonly string[] FileNames = { "eau", "cloches", "oiseaux", "horloge", "moteur" };

        public readonly int SampleRate;
        readonly float[][] loops = new float[FileNames.Length][];

        public float[] Beep { get; private set; }
        public float[] Chime { get; private set; }

        /// <summary>Résumé lisible : quels sons viennent d'un fichier, lesquels sont synthétisés.</summary>
        public string Report { get; private set; }

        SoundBank(int sampleRate) { SampleRate = sampleRate; }

        public float[] Get(SourceKind kind) { return loops[(int)kind]; }

        /// <param name="customFolder">Dossier des WAV personnalisés (peut être null ou absent).</param>
        /// <param name="progress">Avancement de 0 à 1 (peut être null). Appelé sur le fil de calcul.</param>
        public static SoundBank Build(int sampleRate, string customFolder, Action<float> progress)
        {
            var bank = new SoundBank(sampleRate);
            var report = new StringBuilder();
            int steps = FileNames.Length + 1;
            for (int i = 0; i < FileNames.Length; i++)
            {
                float[] data = null;
                string custom = null;
                if (!string.IsNullOrEmpty(customFolder)) custom = Path.Combine(customFolder, FileNames[i] + ".wav");
                if (custom != null && File.Exists(custom))
                {
                    try
                    {
                        data = WavIO.ReadMono(custom, sampleRate);
                        if (data.Length < sampleRate) throw new InvalidDataException("fichier trop court (moins d'une seconde)");
                        SoundSynth.NormalizeInPlace(data, SoundSynth.TargetRms);
                        report.Append(FileNames[i]).Append(" : fichier ").Append(Path.GetFileName(custom)).Append('\n');
                    }
                    catch (Exception e)
                    {
                        data = null;
                        report.Append(FileNames[i]).Append(" : fichier ignoré (").Append(e.Message).Append("), son synthétisé\n");
                    }
                }
                if (data == null)
                {
                    data = SoundSynth.Synthesize((SourceKind)i, sampleRate, LoopSeconds, 100 + 17 * i);
                    if (custom == null || !File.Exists(custom)) report.Append(FileNames[i]).Append(" : synthétisé\n");
                }
                bank.loops[i] = data;
                if (progress != null) progress((i + 1f) / steps);
            }
            bank.Beep = SoundSynth.Beep(sampleRate, 800.0, 0.15);
            bank.Chime = SoundSynth.Chime(sampleRate);
            if (progress != null) progress(1f);
            bank.Report = report.ToString();
            return bank;
        }
    }
}
