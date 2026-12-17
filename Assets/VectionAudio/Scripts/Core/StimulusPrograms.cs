using System;
using System.Collections.Generic;
using System.Globalization;

namespace VectionAudio
{
    /// <summary>Événement horodaté en secondes depuis le début de l'essai.</summary>
    public struct StimEvent
    {
        public double TimeSec;
        public string Type;
        public string Detail;

        public StimEvent(double timeSec, string type, string detail)
        {
            TimeSec = timeSec;
            Type = type;
            Detail = detail;
        }
    }

    /// <summary>
    /// Programme d'une méthode de stimulation : il place la tête et les sources dans l'espace
    /// en fonction du temps. Les positions sont des fonctions exactes du temps (pas d'accumulation
    /// d'erreurs), ce qui rend chaque essai reproductible avec la même graine.
    /// </summary>
    public abstract class StimulusProgram
    {
        public const double RingRadius = 2.5;   // m, distance des sons repères
        static readonly SourceKind[] RingKinds = { SourceKind.Eau, SourceKind.Oiseaux, SourceKind.Cloches, SourceKind.Horloge };

        protected readonly StimulusSettings S;
        protected readonly SoundBank Bank;
        protected readonly int SR;
        protected readonly FastRandom Rng;
        readonly Action<double, string, string> emit;

        public readonly List<BinauralVoice> Voices = new List<BinauralVoice>();
        public double ListenerX, ListenerZ, ListenerYawDeg;

        public virtual bool UsesReverb { get { return true; } }

        protected StimulusProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
        {
            S = s;
            Bank = bank;
            SR = bank.SampleRate;
            Rng = new FastRandom(s.Seed);
            this.emit = emit;
        }

        protected void Emit(double t, string type, string detail)
        {
            if (emit != null) emit(t, type, detail);
        }

        protected static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        protected static string Side(int dir) { return dir > 0 ? "droite" : (dir < 0 ? "gauche" : "aucun"); }

        /// <summary>Met à jour les positions pour l'instant t (secondes depuis le début).</summary>
        public abstract void Control(double t);

        /// <summary>Son non spatial, identique aux deux oreilles (glissando, bruit rose).</summary>
        public virtual void RenderDiotic(float[] left, float[] right, int off, int n) { }

        protected BinauralVoice AddSource(SourceKind kind, double x, double z)
        {
            float[] data = Bank.Get(kind);
            var v = new BinauralVoice(SR, data, true, Rng.RangeInt(0, data.Length));
            v.X = x;
            v.Z = z;
            v.Label = kind.ToString();
            v.SourceGain = kind == SourceKind.Moteur ? 0.8f : 1f;
            Voices.Add(v);
            return v;
        }

        /// <summary>Place 1 à 4 sons repères en cercle autour de la tête (0° = devant). Renvoie leurs azimuts.</summary>
        protected List<double> AddRing(int count)
        {
            count = Math.Max(1, Math.Min(RingKinds.Length, count));
            var azimuths = new List<double>();
            for (int i = 0; i < count; i++)
            {
                double a = 360.0 * i / count;
                azimuths.Add(a);
                AddSource(RingKinds[i], RingRadius * Math.Sin(a * Dsp.DegToRad), RingRadius * Math.Cos(a * Dsp.DegToRad));
            }
            return azimuths;
        }
    }

    /// <summary>Crée le programme qui correspond à la méthode choisie.</summary>
    public static class StimulusFactory
    {
        public static StimulusProgram Create(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
        {
            switch (s.Method)
            {
                case MethodId.RotationContinue: return new ContinuousRotationProgram(s, bank, emit);
                case MethodId.ChampIncoherent: return new IncoherentFieldProgram(s, bank, emit);
                case MethodId.ViragesAnnonces:
                case MethodId.ViragesImprevisibles:
                case MethodId.IndicesTrompeurs: return new TurnsProgram(s, bank, emit);
                case MethodId.DefilementLineaire: return new LinearProgram(s, bank, emit);
                case MethodId.Glissando: return new GlissandoProgram(s, bank, emit);
                default: return new ControlProgram(s, bank, emit);
            }
        }
    }

    /// <summary>1. Les sons sont fixes dans le monde, la tête tourne à vitesse constante.</summary>
    public sealed class ContinuousRotationProgram : StimulusProgram
    {
        readonly double speed, ramp;

        public ContinuousRotationProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            AddRing(S.SourceCount);
            int dir = S.RotationDirection >= 0 ? 1 : -1;
            speed = dir * S.RotationSpeedDegPerSec;
            ramp = Math.Max(0.0, S.RampSec);
            Emit(0.0, "rotation", "vitesse_deg_s=" + F(S.RotationSpeedDegPerSec) + " sens=" + Side(dir) + " rampe_s=" + F(ramp));
        }

        public override void Control(double t)
        {
            ListenerYawDeg = speed * Dsp.RampIntegral(t, ramp);
        }
    }

    /// <summary>2. Chaque source tourne à sa propre vitesse, dans son propre sens. La tête ne bouge pas.</summary>
    public sealed class IncoherentFieldProgram : StimulusProgram
    {
        static readonly double[] Factors = { 1.0, -0.65, 0.4, -1.25 };
        readonly List<double> startAzimuths;
        readonly double speed, ramp;

        public IncoherentFieldProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            startAzimuths = AddRing(Math.Max(2, S.SourceCount));
            int dir = S.RotationDirection >= 0 ? 1 : -1;
            speed = dir * S.RotationSpeedDegPerSec;
            ramp = Math.Max(0.0, S.RampSec);
            Emit(0.0, "champ_incoherent", "vitesse_deg_s=" + F(S.RotationSpeedDegPerSec) + " facteurs=1/-0.65/0.4/-1.25");
        }

        public override void Control(double t)
        {
            double g = Dsp.RampIntegral(t, ramp);
            for (int i = 0; i < Voices.Count; i++)
            {
                double a = (startAzimuths[i] + Factors[i] * speed * g) * Dsp.DegToRad;
                Voices[i].X = RingRadius * Math.Sin(a);
                Voices[i].Z = RingRadius * Math.Cos(a);
            }
        }
    }

    /// <summary>
    /// 3, 4 et 5. Des virages de la tête, séparés par des pauses.
    /// Annoncés : un bip latéralisé précède chaque virage (même côté).
    /// Imprévisibles : pauses et sens au hasard, sans bip.
    /// Indices trompeurs : le bip est suivi du virage annoncé seulement selon la fiabilité choisie ;
    /// sinon le virage n'arrive pas (« absent ») ou part dans l'autre sens (« inverse »).
    /// </summary>
    public sealed class TurnsProgram : StimulusProgram
    {
        struct Turn
        {
            public double Start;
            public int Dir;          // +1 droite, -1 gauche, 0 aucun virage (indice trompeur « absent »)
            public double CueTime;   // < 0 : pas de bip
            public int CueSide;
            public string Outcome;
        }

        const double CueAzimuthDeg = 70.0;
        const double CueDistance = 1.5;

        readonly List<Turn> turns = new List<Turn>();
        readonly double angle, duration;
        readonly BinauralVoice cue;
        int nextCue, nextStartEvent, current;
        double completedYaw;
        int cueSide = 1;

        public int TurnCount { get { return turns.Count; } }

        public TurnsProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            AddRing(S.SourceCount);
            angle = S.TurnAngleDeg;
            duration = Math.Max(0.5, S.TurnDurationSec);
            cue = new BinauralVoice(SR, Bank.Beep, false, 0);
            cue.Label = "indice";
            Voices.Add(cue);
            BuildPlan();
            Emit(0.0, "plan", "virages=" + turns.Count + " angle_deg=" + F(angle) + " duree_virage_s=" + F(duration));
        }

        int RandomDirection(ref int lastDir, ref int run)
        {
            int dir = Rng.NextDouble() < 0.5 ? -1 : 1;
            if (dir == lastDir && run >= 3) dir = -dir;      // pas plus de 3 virages de suite du même côté
            run = dir == lastDir ? run + 1 : 1;
            lastDir = dir;
            return dir;
        }

        void BuildPlan()
        {
            bool cues = S.Method != MethodId.ViragesImprevisibles;
            double lead = Math.Max(0.5, S.CueLeadSec);
            double end = S.DurationSec - StimulusRenderer.FadeOutSec - 1.0;
            double t = cues ? Math.Max(5.0, lead + StimulusRenderer.FadeInSec + 1.0) : Rng.Range(4.0, 8.0);
            int lastDir = 0, run = 0;
            while (t + duration <= end)
            {
                int dir = RandomDirection(ref lastDir, ref run);
                var turn = new Turn { Start = t, Dir = dir, CueTime = -1.0, CueSide = 0, Outcome = "sans_indice" };
                if (cues)
                {
                    turn.CueTime = t - lead;
                    turn.CueSide = dir;
                    turn.Outcome = "valide";
                    if (S.Method == MethodId.IndicesTrompeurs && Rng.NextDouble() >= S.CueReliability)
                    {
                        if (Rng.NextDouble() < 0.5) { turn.Dir = 0; turn.Outcome = "absent"; }
                        else { turn.Dir = -dir; turn.Outcome = "inverse"; }
                    }
                }
                turns.Add(turn);
                double rest = S.Method == MethodId.ViragesImprevisibles
                    ? Rng.Range(Math.Min(S.RandomRestMinSec, S.RandomRestMaxSec), Math.Max(S.RandomRestMinSec, S.RandomRestMaxSec))
                    : S.RegularRestSec;
                t += duration + Math.Max(0.5, rest);
            }
        }

        public override void Control(double t)
        {
            // bips d'annonce
            while (nextCue < turns.Count && (turns[nextCue].CueTime < 0.0 || t >= turns[nextCue].CueTime))
            {
                Turn tr = turns[nextCue];
                if (tr.CueTime >= 0.0)
                {
                    cueSide = tr.CueSide;
                    cue.Trigger();
                    Emit(tr.CueTime, "indice", "cote=" + Side(tr.CueSide) + " suite=" + tr.Outcome);
                }
                nextCue++;
            }

            // orientation de la tête : virages terminés + fraction du virage en cours
            while (current < turns.Count && t >= turns[current].Start + duration)
            {
                completedYaw += turns[current].Dir * angle;
                current++;
            }
            double yaw = completedYaw;
            if (current < turns.Count && t >= turns[current].Start)
                yaw += turns[current].Dir * angle * Dsp.TurnShape((t - turns[current].Start) / duration);
            ListenerYawDeg = yaw;

            while (nextStartEvent < turns.Count && t >= turns[nextStartEvent].Start)
            {
                Turn tr = turns[nextStartEvent];
                if (tr.Dir == 0) Emit(tr.Start, "virage_absent", "annonce=" + Side(tr.CueSide));
                else Emit(tr.Start, "virage", "sens=" + Side(tr.Dir) + " angle_deg=" + F(angle) + " suite=" + tr.Outcome);
                nextStartEvent++;
            }

            // le bip reste attaché à la tête, à 70° du côté annoncé
            double a = (ListenerYawDeg + cueSide * CueAzimuthDeg) * Dsp.DegToRad;
            cue.X = ListenerX + CueDistance * Math.Sin(a);
            cue.Z = ListenerZ + CueDistance * Math.Cos(a);
        }
    }

    /// <summary>6. La tête avance en ligne droite; des sons placés de chaque côté défilent et se recyclent.</summary>
    public sealed class LinearProgram : StimulusProgram
    {
        const int Count = 6;
        const double Spacing = 5.0, Lateral = 2.0, Window = 15.0, Ramp = 3.0;
        static readonly SourceKind[] Kinds =
        {
            SourceKind.Eau, SourceKind.Oiseaux, SourceKind.Cloches, SourceKind.Horloge, SourceKind.Moteur, SourceKind.Oiseaux
        };
        readonly double speed;

        public LinearProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            for (int i = 0; i < Count; i++)
            {
                double z = -Window + (i + 0.5) * Spacing;
                double x = i % 2 == 0 ? -Lateral : Lateral;
                AddSource(Kinds[i], x, z);
            }
            int dir = S.LinearDirection >= 0 ? 1 : -1;
            speed = dir * S.LinearSpeed;
            Emit(0.0, "defilement", "vitesse_m_s=" + F(S.LinearSpeed) + " sens=" + (dir > 0 ? "avant" : "arriere"));
            Control(0.0);
        }

        public override void Control(double t)
        {
            ListenerZ = speed * Dsp.RampIntegral(t, Ramp);
            for (int i = 0; i < Voices.Count; i++)
            {
                BinauralVoice v = Voices[i];
                double rel = v.Z - ListenerZ;
                if (rel < -Window) { v.Z += Count * Spacing; v.Snap = true; }
                else if (rel > Window) { v.Z -= Count * Spacing; v.Snap = true; }
                rel = v.Z - ListenerZ;
                v.ProgramGain = (float)(1.0 - Dsp.SmoothStep(Window - 5.0, Window, Math.Abs(rel)));
            }
        }
    }

    /// <summary>
    /// 7. Glissando de Shepard-Risset : 10 sinusoïdes espacées d'une octave glissent ensemble
    /// sous une enveloppe fixe en cloche (sur l'échelle des octaves), d'où l'illusion d'une descente
    /// (ou montée) sans fin. Mêmes réglages que le script Python fourni plus tôt (grille sur do 4,
    /// 16 Hz à 16,7 kHz, vitesse en octaves par minute). Variante : un simple balayage de fréquence.
    /// </summary>
    public sealed class GlissandoProgram : StimulusProgram
    {
        const int Octaves = 10;
        const double FMin = 261.63 / 16.0;
        const double SweepTop = 1600.0, SweepOctaves = 3.0;
        const double Ln2 = 0.69314718055994530942;

        readonly double[] pos = new double[Octaves];
        readonly double[] phase = new double[Octaves];
        readonly double[] sweepPos = new double[2];
        readonly double[] sweepPhase = new double[2];
        readonly double step;          // octaves par échantillon (signé)
        readonly int dir;
        readonly double gain;

        public override bool UsesReverb { get { return false; } }

        public GlissandoProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            dir = S.GlissandoDirection < 0 ? -1 : 1;
            step = dir * Math.Max(0.1, S.GlissandoOctavesPerMin) / 60.0 / SR;
            for (int k = 0; k < Octaves; k++)
            {
                pos[k] = k;
                phase[k] = Rng.Range(0.0, Dsp.TwoPi);
            }
            sweepPos[0] = 0.0;
            sweepPos[1] = SweepOctaves / 2.0;
            // niveau efficace théorique : Shepard ~ sqrt(0.5 * 10 * 3/8), balayage ~ sqrt(0.5)
            gain = S.SimpleSweep ? SoundSynth.TargetRms / Math.Sqrt(0.5) : SoundSynth.TargetRms / Math.Sqrt(0.5 * Octaves * 0.375);
            gain *= 1.4;   // à peu près le niveau d'une scène de plusieurs sources
            Emit(0.0, "glissando", "type=" + (S.SimpleSweep ? "balayage" : "shepard-risset")
                                    + " sens=" + (dir < 0 ? "descendant" : "montant")
                                    + " octaves_min=" + F(S.GlissandoOctavesPerMin));
        }

        public override void Control(double t) { }

        public override void RenderDiotic(float[] left, float[] right, int off, int n)
        {
            if (!S.SimpleSweep)
            {
                for (int i = 0; i < n; i++)
                {
                    double sum = 0.0;
                    for (int k = 0; k < Octaves; k++)
                    {
                        double p = pos[k] + step;
                        if (p < 0.0) p += Octaves;
                        else if (p >= Octaves) p -= Octaves;
                        pos[k] = p;
                        double f = FMin * Math.Exp(p * Ln2);
                        double ph = phase[k] + Dsp.TwoPi * f / SR;
                        if (ph > Dsp.TwoPi) ph -= Dsp.TwoPi;
                        phase[k] = ph;
                        double env = 0.5 - 0.5 * Math.Cos(Dsp.TwoPi * p / Octaves);
                        sum += env * Math.Sin(ph);
                    }
                    float v = (float)(sum * gain);
                    left[off + i] += v;
                    right[off + i] += v;
                }
            }
            else
            {
                double absStep = Math.Abs(step);
                double fLow = SweepTop / Math.Pow(2.0, SweepOctaves);
                for (int i = 0; i < n; i++)
                {
                    double sum = 0.0;
                    for (int k = 0; k < 2; k++)
                    {
                        double p = sweepPos[k] + absStep;
                        if (p >= SweepOctaves) p -= SweepOctaves;
                        sweepPos[k] = p;
                        double f = dir < 0 ? SweepTop * Math.Exp(-p * Ln2) : fLow * Math.Exp(p * Ln2);
                        double ph = sweepPhase[k] + Dsp.TwoPi * f / SR;
                        if (ph > Dsp.TwoPi) ph -= Dsp.TwoPi;
                        sweepPhase[k] = ph;
                        double win = Math.Sin(Math.PI * p / SweepOctaves);   // les deux voix se relaient sans clic
                        sum += win * Math.Sin(ph);
                    }
                    float v = (float)(sum * gain);
                    left[off + i] += v;
                    right[off + i] += v;
                }
            }
        }
    }

    /// <summary>8. Contrôle : mêmes sons immobiles (variante 0) ou bruit rose stable (variante 1).</summary>
    public sealed class ControlProgram : StimulusProgram
    {
        const float PinkRmsCorrection = 1.0f / 0.1946f;  // niveau efficace mesuré de PinkNoise : 0,1946
        readonly PinkNoise pink;
        readonly float pinkGain;

        public override bool UsesReverb { get { return S.ControlVariant == 0; } }

        public ControlProgram(StimulusSettings s, SoundBank bank, Action<double, string, string> emit)
            : base(s, bank, emit)
        {
            if (S.ControlVariant == 0)
            {
                AddRing(S.SourceCount);
                Emit(0.0, "controle", "variante=scene_immobile");
            }
            else
            {
                pink = new PinkNoise(S.Seed);
                pinkGain = SoundSynth.TargetRms * 1.4f * PinkRmsCorrection;
                Emit(0.0, "controle", "variante=bruit_rose");
            }
        }

        public override void Control(double t) { }

        public override void RenderDiotic(float[] left, float[] right, int off, int n)
        {
            if (pink == null) return;
            for (int i = 0; i < n; i++)
            {
                float v = pink.Next() * pinkGain;
                left[off + i] += v;
                right[off + i] += v;
            }
        }
    }
}
