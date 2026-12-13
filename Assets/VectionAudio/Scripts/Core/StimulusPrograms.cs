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
                case MethodId.ViragesAnnonces:
                case MethodId.ViragesImprevisibles:
                case MethodId.IndicesTrompeurs: return new TurnsProgram(s, bank, emit);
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
