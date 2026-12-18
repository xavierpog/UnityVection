using System;
using UnityEngine;

namespace VectionAudio
{
    /// <summary>
    /// Pont entre Unity et le moteur audio. Une AudioSource sans clip sert de « générateur » :
    /// Unity appelle OnAudioFilterRead sur le fil audio et on y écrit directement le son calculé.
    /// Aucun spatialiseur, aucun plugin natif, aucun package n'est nécessaire.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class AudioEngine : MonoBehaviour
    {
        volatile AudioEngineCore core;
        volatile bool errorLogged;

        public AudioEngineCore Core { get { return core; } }

        /// <summary>Branche le moteur et démarre l'AudioSource (à appeler sur le fil principal).</summary>
        public void Attach(AudioEngineCore engineCore)
        {
            core = engineCore;
            AudioSource src = GetComponent<AudioSource>();
            src.playOnAwake = false;
            src.clip = null;
            src.loop = true;
            src.spatialBlend = 0f;        // son 2D : la spatialisation est faite par notre propre code
            src.volume = 1f;
            src.priority = 0;
            src.dopplerLevel = 0f;
            src.bypassReverbZones = true;
            src.Play();
        }

        /// <summary>Débranche le moteur : la sortie devient silencieuse (pendant un rechargement des sons).</summary>
        public void Detach()
        {
            core = null;
        }

        /// <summary>Relance l'AudioSource (après un changement de périphérique audio, par exemple).</summary>
        public void Restart()
        {
            AudioSource src = GetComponent<AudioSource>();
            if (src == null) return;
            src.Stop();
            src.Play();
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            AudioEngineCore c = core;
            if (c == null) return;
            try
            {
                c.Process(data, channels);
            }
            catch (Exception e)
            {
                Array.Clear(data, 0, data.Length);
                if (!errorLogged)
                {
                    errorLogged = true;
                    Debug.LogException(e);
                }
            }
        }
    }
}
