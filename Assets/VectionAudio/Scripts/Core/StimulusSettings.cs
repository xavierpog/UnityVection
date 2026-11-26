using System;
using System.Globalization;
using System.Text;

namespace VectionAudio
{
    /// <summary>Les méthodes de stimulation sonore proposées dans la démo.</summary>
    public enum MethodId
    {
        RotationContinue = 0,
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

        // rotation (continue ou champ incohérent)
        public float RotationSpeedDegPerSec = 60f;
        public int RotationDirection = 1;          // +1 : la personne « tourne » vers la droite
        public float RampSec = 3f;

        public int Seed = 1;

        public StimulusSettings Clone() { return (StimulusSettings)MemberwiseClone(); }

    }

}
