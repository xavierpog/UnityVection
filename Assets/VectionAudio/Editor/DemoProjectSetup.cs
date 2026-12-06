using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VectionAudio.EditorTools
{
    /// <summary>
    /// À la première ouverture du projet : crée la scène de démo, l'ouvre et l'ajoute à la liste
    /// des scènes du build. Menu « Vection » pour recréer la scène ou ouvrir le dossier des résultats.
    /// Tout est fait par l'API de Unity (aucun fichier de scène écrit à la main).
    /// </summary>
    [InitializeOnLoad]
    static class DemoProjectSetup
    {
        const string ScenePath = "Assets/Scenes/DemoVection.unity";

        static DemoProjectSetup()
        {
            EditorApplication.delayCall += AutoSetup;
        }

        static void AutoSetup()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                PlayerSettings.runInBackground = true;
                if (File.Exists(ScenePath))
                {
                    EnsureInBuildSettings();
                    return;
                }
                if (EditorSceneManager.GetActiveScene().isDirty)
                {
                    Debug.Log("[Vection] Scène de démo absente. Utilisez le menu Vection > Créer la scène de démo.");
                    return;
                }
                CreateScene();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Vection] Configuration automatique impossible (" + e.Message
                                 + "). Utilisez le menu Vection > Créer la scène de démo, ou appuyez simplement sur Play.");
            }
        }

        [MenuItem("Vection/Créer la scène de démo")]
        static void CreateSceneMenu()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Vection", "Quittez d'abord le mode Play.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { EditorSceneManager.GetActiveScene() })) return;
            CreateScene();
        }

        static void CreateScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
            cam.cullingMask = 0;
            camGo.AddComponent<AudioListener>();

            var demo = new GameObject("Demo vection auditive");
            demo.AddComponent<DemoController>();   // ajoute aussi AudioEngine et AudioSource

            EditorSceneManager.SaveScene(scene, ScenePath, false);
            EnsureInBuildSettings();
            Debug.Log("[Vection] Scène de démo créée (" + ScenePath + "). Appuyez sur Play.");
        }

        static void EnsureInBuildSettings()
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (EditorBuildSettingsScene s in list)
            {
                if (s.path == ScenePath) return;
            }
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        [MenuItem("Vection/Ouvrir le dossier des résultats")]
        static void OpenResultsFolder()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Resultats"));
            Directory.CreateDirectory(path);
            EditorUtility.RevealInFinder(path);
        }
    }
}
