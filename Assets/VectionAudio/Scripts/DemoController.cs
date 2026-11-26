using System;
using System.Globalization;
using System.Threading;
using UnityEngine;

namespace VectionAudio
{
    /// <summary>
    /// Premier prototype : une seule méthode, la rotation continue au casque.
    /// Interface IMGUI minimale (rien à installer) : écouter, arrêter, régler le volume.
    /// </summary>
    [RequireComponent(typeof(AudioEngine))]
    public sealed class DemoController : MonoBehaviour
    {
        enum State { Loading, Ready, Playing, Error }

        const float DurationSec = 60f;

        State state = State.Loading;
        AudioEngine engine;
        AudioEngineCore core;
        SoundBank bank;
        int sampleRate;
        volatile float loadProgress;
        volatile bool loadDone;
        volatile SoundBank loadedBank;
        volatile string loadError;

        StimulusRenderer renderer;
        double playStart;
        float masterDb = -6f;
        bool startRequested, stopRequested;

        bool stylesReady;
        GUIStyle titleStyle, bigStyle, wrapStyle;

        void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            EnsureCameraAndListener();
            engine = GetComponent<AudioEngine>();
            if (engine == null) engine = gameObject.AddComponent<AudioEngine>();

            sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate <= 0) sampleRate = 48000;
            int sr = sampleRate;
            var thread = new Thread(() =>
            {
                try { loadedBank = SoundBank.Build(sr, p => loadProgress = p); }
                catch (Exception e) { loadError = e.Message; }
                loadDone = true;
            });
            thread.IsBackground = true;
            thread.Name = "Preparation des sons";
            thread.Start();
        }

        void OnDestroy()
        {
            if (core != null) core.StopAll();
        }

        static void EnsureCameraAndListener()
        {
            Camera cam = Camera.main;
            if (cam == null) cam = UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (cam == null)
            {
                var go = new GameObject("Camera");
                cam = go.AddComponent<Camera>();
                go.tag = "MainCamera";
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
            cam.cullingMask = 0;   // rien à afficher : seulement l'interface
            if (UnityEngine.Object.FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
        }

        void Update()
        {
            if (state == State.Loading && loadDone)
            {
                if (loadedBank == null)
                {
                    state = State.Error;
                    return;
                }
                bank = loadedBank;
                core = new AudioEngineCore(sampleRate);
                core.MasterGain = Dsp.DbToGain(masterDb);
                engine.Attach(core);
                state = State.Ready;
            }

            if (startRequested && state == State.Ready)
            {
                var s = new StimulusSettings
                {
                    Method = MethodId.RotationContinue,
                    DurationSec = DurationSec,
                    Seed = new System.Random().Next(1, 1000000)
                };
                renderer = new StimulusRenderer(s, bank);
                core.Play(renderer);
                playStart = Time.realtimeSinceStartupAsDouble;
                state = State.Playing;
            }
            startRequested = false;

            if (stopRequested && renderer != null) renderer.RequestStop();
            stopRequested = false;

            if (state == State.Playing)
            {
                StimEvent ev;
                while (renderer.Events.TryDequeue(out ev)) { }   // pas encore de fichier de résultats
                if (renderer.Finished)
                {
                    renderer = null;
                    state = State.Ready;
                }
            }
        }

        void EnsureStyles()
        {
            if (stylesReady) return;
            GUI.skin.label.fontSize = 15;
            GUI.skin.button.fontSize = 15;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            wrapStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            stylesReady = true;
        }

        void OnGUI()
        {
            EnsureStyles();
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && state == State.Playing)
            {
                stopRequested = true;
                e.Use();
            }

            float scale = Mathf.Clamp(Screen.height / 900f, 0.7f, 2.5f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;

            GUILayout.BeginArea(new Rect(20f, 14f, Mathf.Min(w - 40f, 900f), h - 28f));
            GUILayout.Label("Démo de vection auditive (son seulement)", titleStyle);
            GUILayout.Label("Prototype : rotation continue au casque", wrapStyle);
            GUILayout.Space(16f);

            if (state == State.Loading)
            {
                GUILayout.Label("Préparation des sons... " + Mathf.RoundToInt(loadProgress * 100f) + " %", bigStyle);
            }
            else if (state == State.Error)
            {
                GUILayout.Label("Impossible de préparer les sons (" + loadError + ").", wrapStyle);
            }
            else
            {
                GUILayout.Label("Les sons (eau, oiseaux, cloches, horloge) restent fixes autour de la personne pendant qu'elle "
                                + "« tourne » vers la droite à 60 degrés par seconde. À écouter au casque, les yeux fermés.", wrapStyle);
                GUILayout.Space(20f);
                if (state == State.Playing)
                {
                    double t = Math.Min(Time.realtimeSinceStartupAsDouble - playStart, DurationSec);
                    GUILayout.Label(((int)t).ToString(CultureInfo.InvariantCulture) + " s / " + DurationSec + " s", bigStyle, GUILayout.Height(70f));
                    if (GUILayout.Button("Arrêter (Échap)", GUILayout.Height(44f), GUILayout.Width(260f))) stopRequested = true;
                }
                else
                {
                    if (GUILayout.Button("Écouter (" + DurationSec + " s)", GUILayout.Height(44f), GUILayout.Width(260f))) startRequested = true;
                }
                GUILayout.Space(20f);
                GUILayout.BeginHorizontal();
                GUILayout.Label("Volume général", GUILayout.Width(160f));
                float v = Mathf.Round(GUILayout.HorizontalSlider(masterDb, -40f, 0f, GUILayout.Width(260f)));
                GUILayout.Label("  " + v.ToString("0", CultureInfo.InvariantCulture) + " dB");
                GUILayout.EndHorizontal();
                if (Math.Abs(v - masterDb) > 0.01f)
                {
                    masterDb = v;
                    if (core != null) core.MasterGain = Dsp.DbToGain(masterDb);
                }
            }
            GUILayout.EndArea();
        }
    }
}
