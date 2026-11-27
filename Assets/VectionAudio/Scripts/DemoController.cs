using System;
using System.Globalization;
using System.Threading;
using UnityEngine;

namespace VectionAudio
{
    /// <summary>
    /// Interface de la démo (IMGUI : rien à installer, fonctionne avec n'importe quel réglage d'entrée).
    /// Choix de la méthode, réglages, écoute. Pas encore d'essais ni de fichiers de résultats.
    /// </summary>
    [RequireComponent(typeof(AudioEngine))]
    public sealed class DemoController : MonoBehaviour
    {
        enum State { Loading, Setup, Playing, Error }
        enum UiAction { None, Play, Stop }

        const float LabelWidth = 250f;

        readonly StimulusSettings settings = new StimulusSettings();
        float masterDb = -6f;

        State state = State.Loading;
        UiAction pendingAction = UiAction.None;
        AudioEngine engine;
        AudioEngineCore core;
        SoundBank bank;
        int sampleRate;
        volatile float loadProgress;
        volatile bool loadDone;
        volatile SoundBank loadedBank;
        volatile string loadError;

        StimulusRenderer renderer;
        StimulusSettings playSettings;
        double playStart;

        string[] methodNames;
        bool stylesReady;
        GUIStyle titleStyle, bigStyle, wrapStyle, smallStyle;

        void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            EnsureCameraAndListener();
            engine = GetComponent<AudioEngine>();
            if (engine == null) engine = gameObject.AddComponent<AudioEngine>();
            methodNames = new string[MethodCatalog.All.Length];
            for (int i = 0; i < methodNames.Length; i++) methodNames[i] = MethodCatalog.Name(MethodCatalog.All[i]);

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
            double now = Time.realtimeSinceStartupAsDouble;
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
                state = State.Setup;
            }

            UiAction action = pendingAction;
            pendingAction = UiAction.None;
            if (action == UiAction.Play && state == State.Setup)
            {
                core.TestSound = false;
                settings.Seed = new System.Random().Next(1, 1000000);
                playSettings = settings.Clone();
                renderer = new StimulusRenderer(playSettings, bank);
                core.Play(renderer);
                playStart = now;
                state = State.Playing;
            }
            else if (action == UiAction.Stop && renderer != null)
            {
                renderer.RequestStop();
            }

            if (state == State.Playing)
            {
                StimEvent ev;
                while (renderer.Events.TryDequeue(out ev)) { }   // pas encore de fichier de résultats
                if (renderer.Finished)
                {
                    renderer = null;
                    state = State.Setup;
                }
            }
        }

        // ------------------------------------------------------------------ interface

        void EnsureStyles()
        {
            if (stylesReady) return;
            GUI.skin.label.fontSize = 15;
            GUI.skin.button.fontSize = 15;
            GUI.skin.toggle.fontSize = 15;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            wrapStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            stylesReady = true;
        }

        void OnGUI()
        {
            EnsureStyles();
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && state == State.Playing)
            {
                pendingAction = UiAction.Stop;
                e.Use();
            }

            float scale = Mathf.Clamp(Screen.height / 900f, 0.7f, 2.5f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;

            GUILayout.BeginArea(new Rect(20f, 14f, w - 40f, h - 28f));
            GUILayout.Label("Démo de vection auditive (son seulement)", titleStyle);
            GUILayout.Label("Sortie audio " + sampleRate + " Hz", smallStyle);
            GUILayout.Space(6f);
            switch (state)
            {
                case State.Loading:
                    GUILayout.Space(60f);
                    GUILayout.Label("Préparation des sons... " + Mathf.RoundToInt(loadProgress * 100f) + " %", bigStyle);
                    break;
                case State.Setup: DrawSetup(); break;
                case State.Playing: DrawPlaying(); break;
                default:
                    GUILayout.Label("Impossible de préparer les sons (" + loadError + ").", wrapStyle);
                    break;
            }
            GUILayout.EndArea();
        }

        void DrawSetup()
        {
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical(GUILayout.Width(340f));
            GUILayout.Label("Méthode", titleStyle);
            int idx = Array.IndexOf(MethodCatalog.All, settings.Method);
            int newIdx = GUILayout.SelectionGrid(idx, methodNames, 1, GUILayout.Height(methodNames.Length * 34f));
            if (newIdx != idx && newIdx >= 0) settings.Method = MethodCatalog.All[newIdx];
            GUILayout.Space(10f);
            GUILayout.Label(MethodCatalog.Description(settings.Method), wrapStyle);
            GUILayout.Space(4f);
            GUILayout.Label(MethodCatalog.Expected(settings.Method), wrapStyle);
            GUILayout.EndVertical();

            GUILayout.Space(24f);

            GUILayout.BeginVertical();
            GUILayout.Label("Réglages", titleStyle);
            StimulusSettings s = settings;
            s.DurationSec = Slider("Durée", s.DurationSec, 30f, 300f, 10f, "s");
            if (s.Method == MethodId.RotationContinue)
            {
                s.RotationSpeedDegPerSec = Slider("Vitesse de rotation", s.RotationSpeedDegPerSec, 10f, 120f, 5f, "degrés par s");
                s.RotationDirection = Choice("La personne tourne vers", s.RotationDirection > 0 ? 1 : 0, new[] { "la gauche", "la droite" }) == 1 ? 1 : -1;
                s.RampSec = Slider("Montée en vitesse", s.RampSec, 0f, 10f, 0.5f, "s");
            }
            else
            {
                s.ControlVariant = Choice("Variante", s.ControlVariant, new[] { "Sons immobiles", "Bruit rose" });
            }
            if (s.IsSpatial)
            {
                s.SourceCount = Mathf.RoundToInt(Slider("Nombre de sons autour", s.SourceCount, 1f, 4f, 1f, ""));
                s.ReverbAmount = Slider("Réverbération", s.ReverbAmount, 0f, 0.6f, 0.05f, "");
            }
            GUILayout.Space(12f);
            float newDb = Slider("Volume général", masterDb, -40f, 0f, 1f, "dB");
            if (Math.Abs(newDb - masterDb) > 0.01f)
            {
                masterDb = newDb;
                if (core != null) core.MasterGain = Dsp.DbToGain(masterDb);
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(LabelWidth));
            bool test = core != null && core.TestSound;
            bool newTest = GUILayout.Toggle(test, " Son de test (bruit rose) pour régler le volume");
            if (core != null && newTest != test) core.TestSound = newTest;
            GUILayout.EndHorizontal();
            GUILayout.Space(12f);
            if (GUILayout.Button("Écouter", GUILayout.Height(44f), GUILayout.Width(270f))) pendingAction = UiAction.Play;
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        void DrawPlaying()
        {
            double t = Math.Min(Time.realtimeSinceStartupAsDouble - playStart, playSettings.DurationSec);
            bool stopping = renderer != null && renderer.StopRequested;
            GUILayout.Label(MethodCatalog.Name(playSettings.Method), titleStyle);
            GUILayout.Label(TimeText(t) + " / " + TimeText(playSettings.DurationSec) + (stopping ? "   (arrêt en cours)" : ""),
                            bigStyle, GUILayout.Height(70f));
            GUILayout.Space(10f);
            if (GUILayout.Button("Arrêter (Échap)", GUILayout.Height(40f), GUILayout.Width(260f))) pendingAction = UiAction.Stop;
        }

        float Slider(string label, float value, float min, float max, float step, string unit)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(LabelWidth));
            float v = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(260f));
            if (step > 0f) v = Mathf.Round(v / step) * step;
            v = Mathf.Clamp(v, min, max);
            string txt = step >= 1f ? v.ToString("0", CultureInfo.InvariantCulture)
                                    : v.ToString("0.0#", CultureInfo.InvariantCulture).Replace('.', ',');
            GUILayout.Label("  " + txt + " " + unit, GUILayout.Width(170f));
            GUILayout.EndHorizontal();
            return v;
        }

        int Choice(string label, int value, string[] options)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(LabelWidth));
            int v = GUILayout.Toolbar(Mathf.Clamp(value, 0, options.Length - 1), options,
                                      GUILayout.Width(Mathf.Min(540f, 170f * options.Length)));
            GUILayout.EndHorizontal();
            return v;
        }

        static string TimeText(double seconds)
        {
            int s = Math.Max(0, (int)Math.Floor(seconds));
            return (s / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
