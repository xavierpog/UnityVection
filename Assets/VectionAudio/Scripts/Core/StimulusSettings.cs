using System;
using System.Globalization;
using System.Text;

namespace VectionAudio
{
    /// <summary>Les méthodes de stimulation sonore proposées dans la démo.</summary>
    public enum MethodId
    {
        RotationContinue = 0,
        ChampIncoherent = 1,
        ViragesAnnonces = 2,
        ViragesImprevisibles = 3,
        IndicesTrompeurs = 4,
        DefilementLineaire = 5,
        Glissando = 6,
        Controle = 7
    }

    public enum OutputMode { Casque = 0, HautParleurs = 1 }

    /// <summary>Sons « repères » placés autour de la personne.</summary>
    public enum SourceKind { Eau = 0, Cloches = 1, Oiseaux = 2, Horloge = 3, Moteur = 4 }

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

        // virages (annoncés, imprévisibles, indices trompeurs)
        public float TurnAngleDeg = 90f;
        public float TurnDurationSec = 3f;
        public float RegularRestSec = 6f;          // pause fixe entre deux virages (virages annoncés et indices trompeurs)
        public float RandomRestMinSec = 2f;        // pause au hasard (virages imprévisibles)
        public float RandomRestMaxSec = 10f;
        public float CueLeadSec = 2f;              // avance du bip sur le virage
        public float CueReliability = 0.5f;        // part des indices suivis du virage annoncé

        // défilement linéaire
        public float LinearSpeed = 3f;             // m/s
        public int LinearDirection = 1;            // +1 : la personne avance

        // glissando
        public int GlissandoDirection = -1;        // -1 : descendant
        public float GlissandoOctavesPerMin = 6f;  // 6 = lent, 12 = rapide
        public bool SimpleSweep = false;           // variante : balayage simple

        // contrôle
        public int ControlVariant = 0;             // 0 : scène immobile, 1 : bruit rose

        public int Seed = 1;

        public StimulusSettings Clone() { return (StimulusSettings)MemberwiseClone(); }

        public bool IsSpatial
        {
            get { return Method != MethodId.Glissando && !(Method == MethodId.Controle && ControlVariant == 1); }
        }

        public bool UsesTurns
        {
            get
            {
                return Method == MethodId.ViragesAnnonces || Method == MethodId.ViragesImprevisibles
                       || Method == MethodId.IndicesTrompeurs;
            }
        }

        static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        /// <summary>Réglages utiles de la méthode, au format « cle=valeur », pour le fichier de résultats.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append("duree_s=").Append(F(DurationSec));
            if (IsSpatial)
            {
                sb.Append(" sortie=").Append(Output == OutputMode.Casque ? "casque" : "haut-parleurs");
                sb.Append(" reverb=").Append(F(ReverbAmount));
                if (Method != MethodId.DefilementLineaire) sb.Append(" sources=").Append(SourceCount);
            }
            switch (Method)
            {
                case MethodId.RotationContinue:
                case MethodId.ChampIncoherent:
                    sb.Append(" vitesse_deg_s=").Append(F(RotationSpeedDegPerSec));
                    sb.Append(" sens=").Append(RotationDirection > 0 ? "droite" : "gauche");
                    sb.Append(" rampe_s=").Append(F(RampSec));
                    break;
                case MethodId.ViragesAnnonces:
                case MethodId.ViragesImprevisibles:
                case MethodId.IndicesTrompeurs:
                    sb.Append(" angle_deg=").Append(F(TurnAngleDeg));
                    sb.Append(" duree_virage_s=").Append(F(TurnDurationSec));
                    if (Method == MethodId.ViragesImprevisibles)
                        sb.Append(" pause_s=").Append(F(RandomRestMinSec)).Append('-').Append(F(RandomRestMaxSec));
                    else
                        sb.Append(" pause_s=").Append(F(RegularRestSec)).Append(" avance_indice_s=").Append(F(CueLeadSec));
                    if (Method == MethodId.IndicesTrompeurs) sb.Append(" fiabilite=").Append(F(CueReliability));
                    break;
                case MethodId.DefilementLineaire:
                    sb.Append(" vitesse_m_s=").Append(F(LinearSpeed));
                    sb.Append(" sens=").Append(LinearDirection > 0 ? "avant" : "arriere");
                    break;
                case MethodId.Glissando:
                    sb.Append(" type=").Append(SimpleSweep ? "balayage" : "shepard-risset");
                    sb.Append(" sens=").Append(GlissandoDirection < 0 ? "descendant" : "montant");
                    sb.Append(" octaves_min=").Append(F(GlissandoOctavesPerMin));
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
            MethodId.RotationContinue, MethodId.ChampIncoherent, MethodId.ViragesAnnonces,
            MethodId.ViragesImprevisibles, MethodId.IndicesTrompeurs, MethodId.DefilementLineaire,
            MethodId.Glissando, MethodId.Controle
        };

        public static string Name(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "1. Rotation continue";
                case MethodId.ChampIncoherent: return "2. Champ incohérent";
                case MethodId.ViragesAnnonces: return "3. Virages annoncés";
                case MethodId.ViragesImprevisibles: return "4. Virages imprévisibles";
                case MethodId.IndicesTrompeurs: return "5. Indices trompeurs";
                case MethodId.DefilementLineaire: return "6. Défilement linéaire";
                case MethodId.Glissando: return "7. Glissando de Shepard-Risset";
                default: return "8. Contrôle (aucun mouvement)";
            }
        }

        /// <summary>Identifiant court, sans accent, pour les fichiers CSV.</summary>
        public static string Code(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "rotation_continue";
                case MethodId.ChampIncoherent: return "champ_incoherent";
                case MethodId.ViragesAnnonces: return "virages_annonces";
                case MethodId.ViragesImprevisibles: return "virages_imprevisibles";
                case MethodId.IndicesTrompeurs: return "indices_trompeurs";
                case MethodId.DefilementLineaire: return "defilement_lineaire";
                case MethodId.Glissando: return "glissando";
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
                case MethodId.ChampIncoherent:
                    return "Les mêmes sons bougent chacun à sa vitesse et dans son sens. "
                         + "Rien ne suggère un mouvement unique de la personne.";
                case MethodId.ViragesAnnonces:
                    return "La personne fait des virages à un rythme régulier. "
                         + "Un bip, à gauche ou à droite, annonce chaque virage quelques secondes avant.";
                case MethodId.ViragesImprevisibles:
                    return "Les mêmes virages, mais à des moments et dans des sens imprévisibles, sans aucun bip.";
                case MethodId.IndicesTrompeurs:
                    return "Le bip annonce un virage, mais selon la fiabilité choisie, "
                         + "le virage n'arrive jamais ou part dans l'autre sens.";
                case MethodId.DefilementLineaire:
                    return "Les sons défilent de chaque côté comme si la personne avançait dans une rue.";
                case MethodId.Glissando:
                    return "Un son sans position dans l'espace dont la hauteur semble descendre (ou monter) sans fin. "
                         + "Variante de contrôle : un simple balayage de fréquence.";
                default:
                    return "Les mêmes sons, immobiles, ou un bruit rose stable. Aucun mouvement : sert de ligne de base.";
            }
        }

        public static string Expected(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "Attendu : impression de tourner dans le sens choisi.";
                case MethodId.ChampIncoherent: return "Attendu : peu ou pas de vection (contrôle de la cohérence spatiale).";
                case MethodId.ViragesAnnonces: return "Attendu : vection pendant les virages, mouvement prévisible, moins de malaise.";
                case MethodId.ViragesImprevisibles: return "Attendu : vection inattendue, plus de malaise qu'avec les virages annoncés.";
                case MethodId.IndicesTrompeurs: return "Attendu : erreurs de prédiction. Un indice trompeur est-il pire que pas d'indice ?";
                case MethodId.DefilementLineaire: return "Attendu : impression d'avancer (ou de reculer).";
                case MethodId.Glissando: return "Attendu : impression de descendre ou de monter (vection « métaphorique »).";
                default: return "Attendu : aucune vection.";
            }
        }

        public static string References(MethodId m)
        {
            switch (m)
            {
                case MethodId.RotationContinue: return "Lackner (1977); Riecke et al. (2009); Keshavarz et al. (2014)";
                case MethodId.ChampIncoherent: return "Riecke, Väljamäe et Schulte-Pelkum (2009)";
                case MethodId.ViragesAnnonces: return "Kuiper et al. (2020); Xin et al. (2025); Bao et al. (2026)";
                case MethodId.ViragesImprevisibles: return "Teixeira et al. (2022, 2026)";
                case MethodId.IndicesTrompeurs: return "Kuiper et al. (2020); Dam (2025)";
                case MethodId.DefilementLineaire: return "Väljamäe (2009)";
                case MethodId.Glissando: return "Mursic et al. (2017); Mursic et Palmisano (2020); Smith (2026)";
                default: return "Mursic et al. (2017), bruit de contrôle";
            }
        }
    }
}
