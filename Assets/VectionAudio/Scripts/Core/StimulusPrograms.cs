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
