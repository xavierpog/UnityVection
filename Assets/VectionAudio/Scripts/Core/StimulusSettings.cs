using System;
using System.Globalization;
using System.Text;

namespace VectionAudio
{
    /// <summary>Les méthodes de stimulation sonore proposées dans la démo.</summary>
    public enum MethodId
    {
        RotationContinue = 0,
        Controle = 7
    }

    public enum OutputMode { Casque = 0, HautParleurs = 1 }

    /// <summary>Sons « repères » placés autour de la personne.</summary>
    public enum SourceKind { Eau = 0, Cloches = 1, Oiseaux = 2, Horloge = 3 }

    /// <summary>
    /// Tous les réglages d'un essai. Une copie est faite au début de l'essai :
    /// changer l'interface pendant un essai ne modifie pas le son en cours.
    /// </summary>
    [Serializable]
    public sealed class StimulusSettings
    {
        public MethodId Method = MethodId.RotationContinue;
        public float DurationSec = 90f;

        // sons spatiaux
        public int SourceCount = 4;
        public OutputMode Output = OutputMode.Casque;
        public float ReverbAmount = 0.2f;

        // rotation (continue ou champ incohérent)
        public float RotationSpeedDegPerSec = 60f;
        public int RotationDirection = 1;          // +1 : la personne « tourne » vers la droite
        public float RampSec = 3f;

        // contrôle
        public int ControlVariant = 0;             // 0 : scène immobile, 1 : bruit rose

        public int Seed = 1;

        public StimulusSettings Clone() { return (StimulusSettings)MemberwiseClone(); }

        public bool IsSpatial
        {
            get { return !(Method == MethodId.Controle && ControlVariant == 1); }
        }

        static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        /// <summary>Réglages utiles de la méthode, au format « cle=valeur », pour le fichier de résultats.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("duree_s=").Append(F(DurationSec));
            if (IsSpatial)
            {
                sb.Append(" reverb=").Append(F(ReverbAmount));
                sb.Append(" sources=").Append(SourceCount);
            }
            switch (Method)
            {
                case MethodId.RotationContinue:
                    sb.Append(" vitesse_deg_s=").Append(F(RotationSpeedDegPerSec));
                    sb.Append(" sens=").Append(RotationDirection > 0 ? "droite" : "gauche");
                    sb.Append(" rampe_s=").Append(F(RampSec));
                    break;
                case MethodId.Controle:
                    sb.Append(" variante=").Append(ControlVariant == 0 ? "scene_immobile" : "bruit_rose");
                    break;
            }
            sb.Append(" graine=").Append(Seed);
            return sb.ToString();
        }
    }

    /// <summary>Noms, descriptions et références de chaque méthode (affichés dans l'interface).</summary>
    public static class MethodCatalog
    {
        public static readonly MethodId[] All =
        {
            MethodId.RotationContinue, MethodId.Controle
        };

        public static string Name(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "1. Rotation continue";
                default: return "2. Contrôle (aucun mouvement)";
            }
        }

        /// <summary>Identifiant court, sans accent, pour les fichiers CSV.</summary>
        public static string Code(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "rotation_continue";
                default: return "controle";
            }
        }

        public static string Description(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue:
                    return "Les sons restent fixes autour de la personne pendant qu'elle « tourne » sur elle-même à vitesse constante. "
                         + "C'est la méthode classique de la vection auditive circulaire.";
                default:
                    return "Les mêmes sons, immobiles, ou un bruit rose stable. Aucun mouvement : sert de ligne de base.";
            }
        }

        public static string Expected(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "Attendu : impression de tourner dans le sens choisi.";
                default: return "Attendu : aucune vection.";
            }
        }

        public static string References(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "Lackner (1977); Riecke et al. (2009); Keshavarz et al. (2014)";
                default: return "Mursic et al. (2017), bruit de contrôle";
            }
        }
    }
}
