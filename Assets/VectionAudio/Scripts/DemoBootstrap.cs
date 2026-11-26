using UnityEngine;

namespace VectionAudio
{
    /// <summary>
    /// Filet de sécurité : si on appuie sur Play dans une scène qui ne contient pas la démo
    /// (par exemple la scène « Untitled » par défaut), la démo est créée automatiquement.
    /// </summary>
    static class DemoBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnsureDemoExists()
        {
            if (Object.FindAnyObjectByType<DemoController>() != null) return;
            var go = new GameObject("Demo vection auditive (auto)");
            go.AddComponent<DemoController>();
        }
    }
}
