using System;

namespace VectionAudio
{
    /// <summary>
    /// Une source sonore placée dans l'espace et rendue au casque, entièrement en C#
    /// (aucun plugin natif, aucun « spatializer » à installer).
    ///
    /// Indices simulés pour chaque oreille :
    ///  1. écart de temps entre les oreilles (formule de Woodworth, tête de 8,75 cm);
    ///  2. ombre de la tête, qui atténue les aigus du côté opposé (modèle de Brown et Duda, 1998);
    ///  3. moins d'aigus quand la source est derrière (aide à distinguer l'avant de l'arrière);
    ///  4. distance : niveau en 1/r et délai de propagation (effet Doppler naturel quand la source bouge).
    /// En mode « haut-parleurs », seul un panoramique stéréo simple est appliqué.
    /// </summary>
    public sealed class BinauralVoice
    {
        public const double HeadRadius = 0.0875;       // m
        public const double SpeedOfSound = 343.0;      // m/s
        public const double ReferenceDistance = 2.0;   // gain de 1 à 2 m
        public const double MaxDistance = 50.0;        // m
        const float RearMax = 0.6f;                    // part des aigus retirée quand la source est juste derrière
        const double RearCutoffHz = 2500.0;
        const double AlphaMin = 0.1;                   // Brown et Duda (1998)
        const double ThetaMin = 150.0 * Math.PI / 180.0;
        const float Tiny = 1e-20f;

        readonly int sr;
        readonly float[] ring;
        readonly int mask;
        int w;

        readonly float[] src;
        readonly bool loop;
        int srcPos;
        bool playing;

        /// <summary>Gain propre au son (réglé une fois).</summary>
        public float SourceGain = 1f;
        /// <summary>Gain piloté par le programme (fondus, fenêtre de distance).</summary>
        public float ProgramGain = 1f;
        /// <summary>Position dans le monde en mètres : X vers la droite, Z vers l'avant (au départ).</summary>
        public double X, Z;
        /// <summary>Si vrai, le prochain calcul saute à la nouvelle position sans transition (téléportation).</summary>
        public bool Snap;
        public string Label = "";

        // valeurs au début (…0) et à la fin (…1) du bloc de contrôle courant
        double dL0, dR0, dL1, dR1;
        float gL0, gR0, gL1, gR1, rear0, rear1, send0, send1, pg0, pg1;
        bool hasGeometry;

        // ombre de la tête : filtre du premier ordre par oreille
        float bL0 = 1f, bL1, aL1, bR0 = 1f, bR1, aR1;
        float xL1, yL1, xR1, yR1;
        float rlpL, rlpR;
        readonly float rearCoef;
        readonly double delayOffset;
        readonly double kOverBeta;

        // dernières valeurs calculées (affichage, tests)
        public double LastAzimuthDeg { get; private set; }
        public double LastDistance { get; private set; }

        public BinauralVoice(int sampleRate, float[] source, bool looping, int startOffset)
        {
            sr = sampleRate;
            src = source;
            loop = looping;
            playing = looping && source != null && source.Length > 0;
            if (source != null && source.Length > 0)
                srcPos = ((startOffset % source.Length) + source.Length) % source.Length;

            // ligne à retard assez longue pour 50 m de propagation, quelle que soit la fréquence d'échantillonnage
            int need = (int)(sr * (MaxDistance / SpeedOfSound + 0.02)) + 64;
            int size = 1024;
            while (size < need) size <<= 1;
            ring = new float[size];
            mask = size - 1;

            rearCoef = Dsp.OnePoleCoef(RearCutoffHz, sr);
            delayOffset = HeadRadius / SpeedOfSound * sr + 4.0;
            kOverBeta = (2.0 * sr) / (2.0 * SpeedOfSound / HeadRadius);
        }

        public bool IsPlaying { get { return playing; } }

        /// <summary>Rejoue un son ponctuel depuis le début (ex. le bip d'annonce).</summary>
        public void Trigger()
        {
            if (src == null || src.Length == 0) return;
            srcPos = 0;
            playing = true;
        }

        static double BrownDudaAlpha(double angleFromEarAxis)
        {
            return (1.0 + AlphaMin / 2.0) + (1.0 - AlphaMin / 2.0) * Math.Cos(angleFromEarAxis / ThetaMin * Math.PI);
        }

        void SetShadow(double alpha, out float b0, out float b1, out float a1)
        {
            // H(s) = (1 + alpha s / beta) / (1 + s / beta), transformée bilinéaire (s = 2 fs (1 - z^-1) / (1 + z^-1))
            double k = kOverBeta;
            double a0 = 1.0 + k;
            b0 = (float)((1.0 + alpha * k) / a0);
            b1 = (float)((1.0 - alpha * k) / a0);
            a1 = (float)((1.0 - k) / a0);
        }

        /// <summary>
        /// Calcule les paramètres de la fin du bloc à venir à partir de la position de la tête.
        /// yawDeg : orientation de la tête (0 = vers +Z, positif = tournée vers la droite).
        /// </summary>
        public void UpdateGeometry(double listenerX, double listenerZ, double yawDeg, OutputMode mode)
        {
            double dx = X - listenerX, dz = Z - listenerZ;
            double yaw = yawDeg * Dsp.DegToRad;
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
            double xh = dx * cy - dz * sy;   // vers la droite de la tête
            double zh = dx * sy + dz * cy;   // vers l'avant de la tête
            double r = Math.Sqrt(xh * xh + zh * zh);
            if (r < 1e-6) { zh = 0.3; r = 0.3; }
            double sinLat = Dsp.Clamp(xh / r, -1.0, 1.0);
            double lat = Math.Asin(sinLat);
            double cosFront = zh / r;
            double az = Math.Atan2(xh, zh);
            double dist = Dsp.Clamp(r, 0.3, MaxDistance);
            LastAzimuthDeg = az / Dsp.DegToRad;
            LastDistance = dist;

            float g = (float)Math.Min(ReferenceDistance / Math.Max(dist, 0.5), 3.0);
            double prop = dist / SpeedOfSound * sr;
            double tL, tR, alphaL, alphaR;
            float gl, gr;
            if (mode == OutputMode.Casque)
            {
                double near = -HeadRadius / SpeedOfSound * Math.Abs(sinLat) * sr;  // oreille proche : en avance
                double far = HeadRadius / SpeedOfSound * Math.Abs(lat) * sr;       // oreille lointaine : contourne la tête
                if (sinLat >= 0.0) { tR = near; tL = far; }
                else { tL = near; tR = far; }
                gl = g;
                gr = g;
                alphaR = BrownDudaAlpha(Math.Abs(Dsp.WrapRad(az - Math.PI / 2.0)));
                alphaL = BrownDudaAlpha(Math.Abs(Dsp.WrapRad(az + Math.PI / 2.0)));
            }
            else
            {
                tL = 0.0;
                tR = 0.0;
                double pan = (sinLat + 1.0) * Math.PI / 4.0;   // panoramique à puissance constante
                gl = (float)(g * Math.Cos(pan));
                gr = (float)(g * Math.Sin(pan));
                alphaL = 1.0;
                alphaR = 1.0;
            }
            float rear = (float)(RearMax * Math.Max(0.0, -cosFront));
            double newDL = prop + tL + delayOffset;
            double newDR = prop + tR + delayOffset;

            if (!hasGeometry || Snap)
            {
                dL0 = newDL; dR0 = newDR; gL0 = gl; gR0 = gr;
                rear0 = rear; send0 = g; pg0 = ProgramGain;
            }
            else
            {
                dL0 = dL1; dR0 = dR1; gL0 = gL1; gR0 = gR1;
                rear0 = rear1; send0 = send1; pg0 = pg1;
            }
            dL1 = newDL; dR1 = newDR; gL1 = gl; gR1 = gr;
            rear1 = rear; send1 = g; pg1 = ProgramGain;
            hasGeometry = true;
            Snap = false;
            SetShadow(alphaL, out bL0, out bL1, out aL1);
            SetShadow(alphaR, out bR0, out bR1, out aR1);
        }

        float ReadHermite(double pos)
        {
            double fl = Math.Floor(pos);
            int i = (int)fl;
            float f = (float)(pos - fl);
            float xm1 = ring[(i - 1) & mask];
            float x0 = ring[i & mask];
            float x1 = ring[(i + 1) & mask];
            float x2 = ring[(i + 2) & mask];
            float c1 = 0.5f * (x1 - xm1);
            float c2 = xm1 - 2.5f * x0 + 2f * x1 - 0.5f * x2;
            float c3 = 0.5f * (x2 - xm1) + 1.5f * (x0 - x1);
            return ((c3 * f + c2) * f + c1) * f + x0;
        }

        /// <summary>Ajoute n échantillons dans L, R et dans l'envoi vers la réverbération, à partir de off.</summary>
        public void Render(float[] left, float[] right, float[] send, int off, int n)
        {
            if (!hasGeometry || n <= 0) return;
            float inv = 1f / n;
            for (int i = 0; i < n; i++)
            {
                float x = 0f;
                if (playing)
                {
                    x = src[srcPos] * SourceGain;
                    if (++srcPos >= src.Length)
                    {
                        srcPos = 0;
                        if (!loop) playing = false;
                    }
                }
                ring[w & mask] = x;
                float t = (i + 1) * inv;
                double dl = dL0 + (dL1 - dL0) * t;
                double dr = dR0 + (dR1 - dR0) * t;
                float yl = ReadHermite(w - dl);
                float yr = ReadHermite(w - dr);

                float hl = bL0 * yl + bL1 * xL1 - aL1 * yL1;
                xL1 = yl;
                yL1 = (hl > -Tiny && hl < Tiny) ? 0f : hl;
                float hr = bR0 * yr + bR1 * xR1 - aR1 * yR1;
                xR1 = yr;
                yR1 = (hr > -Tiny && hr < Tiny) ? 0f : hr;

                float rear = rear0 + (rear1 - rear0) * t;
                rlpL += rearCoef * (hl - rlpL);
                rlpR += rearCoef * (hr - rlpR);
                if (rlpL > -Tiny && rlpL < Tiny) rlpL = 0f;
                if (rlpR > -Tiny && rlpR < Tiny) rlpR = 0f;
                float outL = hl - rear * (hl - rlpL);
                float outR = hr - rear * (hr - rlpR);

                float pg = pg0 + (pg1 - pg0) * t;
                left[off + i] += outL * (gL0 + (gL1 - gL0) * t) * pg;
                right[off + i] += outR * (gR0 + (gR1 - gR0) * t) * pg;
                send[off + i] += x * (send0 + (send1 - send0) * t) * pg;
                w++;
            }
        }
    }
}
