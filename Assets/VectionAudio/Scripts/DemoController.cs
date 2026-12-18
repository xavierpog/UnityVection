using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace VectionAudio
{
    /// <summary>
    /// Interface de la démo (IMGUI : rien à installer, fonctionne avec n'importe quel réglage d'entrée).
    /// Déroulement : choix de la méthode et des réglages, décompte, essai (ESPACE = vection,
    /// chiffres + Entrée = cote FMS), questions de fin d'essai, enregistrement dans des CSV locaux.
    /// </summary>
    [RequireComponent(typeof(AudioEngine))]
    public sealed class DemoController : MonoBehaviour
    {
        enum State { Loading, Setup, Countdown, Running, Rating, Error }
        enum UiAction { None, StartTrial, StartPreview, StopTrial, SaveRating, DiscardRating, NewSeed, Retry, Quit }

        struct LoggedEvent
        {
            public double Time;
            public string Type;
            public string Detail;
        }

        const float CountdownSec = 5f;
        const float LabelWidth = 250f;
        static readonly int[] FmsIntervals = { 0, 30, 60 };
        static readonly string[] FmsIntervalLabels = { "Jamais", "Toutes les 30 s", "Toutes les 60 s" };
        static readonly string[] DirectionChoices =
        {
            "Aucune", "Rotation vers la gauche", "Rotation vers la droite", "Vers le haut",
            "Vers le bas", "Vers l'avant", "Vers l'arrière", "Autre"
        };
        static readonly string[] DirectionCodes =
        {
            "aucune", "rotation_gauche", "rotation_droite", "haut", "bas", "avant", "arriere", "autre"
        };
        static readonly string[] TrialHeader =
        {
            "session", "participant", "essai", "date_heure", "methode", "reglages", "duree_prevue_s", "duree_reelle_s",
            "arret_anticipe", "vection_premier_appui_s", "vection_duree_totale_s", "vection_nb_appuis", "fms_max",
            "fms_finale", "intensite_vection_0_10", "direction_percue", "mouvement_inattendu", "commentaire", "fms_au_fil_du_temps"
        };
        static readonly string[] EventHeader = { "session", "participant", "essai", "temps_s", "evenement", "details" };

        // ----- réglages
        readonly StimulusSettings settings = new StimulusSettings();
        string participant = "P01";
        string seedText = "";
        float masterDb = -6f;
        int fmsIntervalIndex = 2;

        // ----- état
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
        volatile int loadGeneration;
        volatile bool audioConfigChanged;
        bool resumeRating;
        string errorMessage = "";

        ResultsLogger logger;
        string sessionId;
        int trialNumber;
        StimulusRenderer renderer;
        StimulusSettings trialSettings;
        bool isPreview;
        double countdownStart, trialStart, lastChimeTime;
        string trialClock = "";
        double trialDuration = -1.0;
        bool stoppedEarly;

        // vection (barre ESPACE)
        bool vectionHeld;
        double vectionPressTime, vectionTotal, vectionOnset = -1.0;
        int vectionCount;

        // cote FMS (0 à 20)
        bool fmsPending;
        double fmsPromptTime;
        string fmsInput = "";
        int fmsMax = -1, fmsLast = -1;
        readonly List<string> fmsValues = new List<string>();

        readonly List<LoggedEvent> events = new List<LoggedEvent>();

        // questions de fin d'essai
        float ratingIntensity, ratingFmsFinal;
        int ratingDirection, ratingUnexpected;
        string ratingComment = "";

        // affichage
        string status = "";
        double statusTime = -100.0;
        bool statusVisible;
        long lastCallbacks;
        double lastCallbackCheck;
        bool audioSilent;
        bool clearFocus;
        Vector2 paramScroll;
        string[] methodNames;
        bool stylesReady;
        GUIStyle titleStyle, bigStyle, wrapStyle, smallStyle, boxStyle, warnStyle;

        // ------------------------------------------------------------------ cycle de vie Unity

        void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            EnsureCameraAndListener();
            engine = GetComponent<AudioEngine>();
            if (engine == null) engine = gameObject.AddComponent<AudioEngine>();

            sessionId = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            SetSeed(NewSeed());
            methodNames = new string[MethodCatalog.All.Length];
            for (int i = 0; i < methodNames.Length; i++) methodNames[i] = MethodCatalog.Name(MethodCatalog.All[i]);

            string primary = null;
            try { primary = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Resultats")); }
            catch (Exception) { primary = null; }
            string fallback = Path.Combine(Application.persistentDataPath, "Resultats");
            logger = new ResultsLogger(primary, fallback);

            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            StartLoading();
        }

        void OnDestroy()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            if (core != null) core.StopAll();
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && vectionHeld && state == State.Running)
            {
                double t = Time.realtimeSinceStartupAsDouble - trialStart;
                VectionRelease(t);
                AddEvent(t, "fenetre_inactive", "ESPACE relachee automatiquement");
            }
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

        static int NewSeed() { return new System.Random().Next(1, 1000000); }

        void SetSeed(int seed)
        {
            settings.Seed = seed;
            seedText = seed.ToString(CultureInfo.InvariantCulture);
        }

        void SetStatus(string text)
        {
            status = text;
            statusTime = Time.realtimeSinceStartupAsDouble;
        }

        // ------------------------------------------------------------------ préparation des sons

        void StartLoading()
        {
            resumeRating = state == State.Rating;   // un essai interrompu garde ses questions de fin
            state = State.Loading;
            loadDone = false;
            loadProgress = 0f;
            loadedBank = null;
            loadError = null;
            if (engine != null) engine.Detach();
            core = null;
            bank = null;
            sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate <= 0) sampleRate = 48000;
            string customFolder = Path.Combine(Application.streamingAssetsPath, "Sons");
            int sr = sampleRate;
            int generation = ++loadGeneration;
            var thread = new Thread(() =>
            {
                SoundBank result = null;
                string error = null;
                try { result = SoundBank.Build(sr, customFolder, p => loadProgress = p); }
                catch (Exception e) { error = e.Message; }
                if (generation != loadGeneration) return;   // un rechargement plus récent a été demandé
                loadedBank = result;
                loadError = error;
                loadDone = true;
            });
            thread.IsBackground = true;
            thread.Name = "Preparation des sons";
            thread.Start();
        }

        void FinishLoading(double now)
        {
            loadDone = false;
            if (loadError != null || loadedBank == null)
            {
                errorMessage = "Impossible de préparer les sons (" + loadError + ").";
                state = State.Error;
                return;
            }
            bank = loadedBank;
            core = new AudioEngineCore(sampleRate, bank.Chime);
            core.MasterGain = Dsp.DbToGain(masterDb);
            engine.Attach(core);
            lastCallbacks = 0;
            lastCallbackCheck = now;
            audioSilent = false;
            state = resumeRating && trialSettings != null ? State.Rating : State.Setup;
            resumeRating = false;
        }

        // Unity peut appeler cet événement hors du fil principal : on note seulement le changement,
        // il est traité dans Update().
        void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            audioConfigChanged = true;
        }

        void HandleAudioConfigurationChange(double now)
        {
            int sr = AudioSettings.outputSampleRate;
            if (sr > 0 && sr != sampleRate)
            {
                if (state == State.Running || state == State.Countdown) InterruptTrial(now, "changement_sortie_audio");
                StartLoading();
                SetStatus("La sortie audio a changé (" + sr + " Hz). Les sons sont recalculés.");
            }
            else if (core != null)
            {
                engine.Restart();
                SetStatus("Sortie audio réinitialisée.");
            }
        }

        // ------------------------------------------------------------------ boucle principale

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (audioConfigChanged)
            {
                audioConfigChanged = false;
                HandleAudioConfigurationChange(now);
            }
            if (state == State.Loading && loadDone) FinishLoading(now);

            if (core != null && now - lastCallbackCheck >= 2.0)
            {
                long c = core.Callbacks;
                audioSilent = c == lastCallbacks;
                lastCallbacks = c;
                lastCallbackCheck = now;
            }

            UiAction action = pendingAction;
            pendingAction = UiAction.None;
            ProcessAction(action, now);

            if (state == State.Countdown && now - countdownStart >= CountdownSec) BeginPlayback(now);
            if (state == State.Running) UpdateRunning(now);
            statusVisible = !string.IsNullOrEmpty(status) && now - statusTime < 12.0;
        }

        void ProcessAction(UiAction action, double now)
        {
            switch (action)
            {
                case UiAction.StartTrial:
                    if (state == State.Setup) StartTrial(false, now);
                    break;
                case UiAction.StartPreview:
                    if (state == State.Setup) StartTrial(true, now);
                    break;
                case UiAction.StopTrial:
                    StopTrial(now);
                    break;
                case UiAction.SaveRating:
                    if (state == State.Rating) FinishRating(true);
                    break;
                case UiAction.DiscardRating:
                    if (state == State.Rating) FinishRating(false);
                    break;
                case UiAction.NewSeed:
                    SetSeed(NewSeed());
                    break;
                case UiAction.Retry:
                    StartLoading();
                    break;
                case UiAction.Quit:
                    Application.Quit();
                    break;
            }
        }

        // ------------------------------------------------------------------ essai

        void StartTrial(bool preview, double now)
        {
            if (core == null || bank == null) return;
            core.TestSound = false;
            isPreview = preview;
            trialSettings = settings.Clone();
            if (preview) trialSettings.DurationSec = Mathf.Min(trialSettings.DurationSec, 15f);
            renderer = new StimulusRenderer(trialSettings, bank);

            vectionHeld = false;
            vectionTotal = 0.0;
            vectionOnset = -1.0;
            vectionCount = 0;
            fmsPending = false;
            fmsInput = "";
            fmsMax = -1;
            fmsLast = -1;
            fmsValues.Clear();
            events.Clear();
            stoppedEarly = false;
            trialDuration = -1.0;
            clearFocus = true;

            if (preview)
            {
                BeginPlayback(now);
            }
            else
            {
                trialNumber++;
                countdownStart = now;
                state = State.Countdown;
            }
        }

        void BeginPlayback(double now)
        {
            trialStart = now;
            lastChimeTime = 0.0;
            trialClock = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            state = State.Running;
            core.Play(renderer);
            AddEvent(0.0, "debut", MethodCatalog.Code(trialSettings.Method) + " " + trialSettings.Describe());
        }

        void UpdateRunning(double now)
        {
            double t = now - trialStart;
            DrainRendererEvents();
            int interval = FmsIntervals[fmsIntervalIndex];
            if (!isPreview && interval > 0 && renderer != null && !renderer.StopRequested
                && t >= lastChimeTime + interval && t < trialSettings.DurationSec - 3.0)
            {
                lastChimeTime += interval;
                if (fmsPending) AddEvent(t, "fms_sans_reponse", "invite_s=" + ResultsLogger.Num(fmsPromptTime, 1));
                core.PlayChime();
                fmsPending = true;
                fmsPromptTime = t;
                fmsInput = "";
                AddEvent(t, "invite_fms", "");
            }
            if (renderer == null || renderer.Finished) EndTrial(now);
        }

        void StopTrial(double now)
        {
            if (state == State.Countdown)
            {
                renderer = null;
                trialNumber--;
                state = State.Setup;
                SetStatus("Essai annulé avant le début.");
                return;
            }
            if (state != State.Running || renderer == null || renderer.StopRequested) return;
            stoppedEarly = true;
            AddEvent(now - trialStart, "arret_demande", "");
            renderer.RequestStop();
        }

        void InterruptTrial(double now, string reason)
        {
            if (state == State.Countdown) { StopTrial(now); return; }
            if (state != State.Running) return;
            stoppedEarly = true;
            AddEvent(now - trialStart, "interruption", reason);
            if (renderer != null) renderer.RequestStop();
            EndTrial(now);
        }

        void EndTrial(double now)
        {
            double t = now - trialStart;
            if (vectionHeld) VectionRelease(t);
            DrainRendererEvents();
            if (trialDuration < 0.0) trialDuration = Math.Min(t, trialSettings.DurationSec);
            renderer = null;
            if (isPreview)
            {
                events.Clear();
                state = State.Setup;
                SetStatus("Aperçu terminé.");
                return;
            }
            var rows = events.OrderBy(e => e.Time).Select(e => new[]
            {
                sessionId, participant, trialNumber.ToString(CultureInfo.InvariantCulture),
                ResultsLogger.Num(e.Time, 3), e.Type, e.Detail ?? ""
            }).ToList();
            if (!logger.AppendRows("evenements.csv", EventHeader, rows)) SetStatus("Attention : " + logger.LastError);
            events.Clear();
            ratingIntensity = 0f;
            ratingDirection = 0;
            ratingUnexpected = 0;
            ratingFmsFinal = fmsLast >= 0 ? fmsLast : 0;
            ratingComment = "";
            state = State.Rating;
        }

        void FinishRating(bool save)
        {
            if (save)
            {
                StimulusSettings s = trialSettings;
                string[] row =
                {
                    sessionId, participant, trialNumber.ToString(CultureInfo.InvariantCulture), trialClock,
                    MethodCatalog.Code(s.Method), s.Describe(), ResultsLogger.Num(s.DurationSec, 1),
                    ResultsLogger.Num(trialDuration, 1), stoppedEarly ? "oui" : "non",
                    vectionOnset >= 0.0 ? ResultsLogger.Num(vectionOnset, 2) : "",
                    ResultsLogger.Num(vectionTotal, 2), vectionCount.ToString(CultureInfo.InvariantCulture),
                    fmsMax >= 0 ? fmsMax.ToString(CultureInfo.InvariantCulture) : "",
                    Mathf.RoundToInt(ratingFmsFinal).ToString(CultureInfo.InvariantCulture),
                    Mathf.RoundToInt(ratingIntensity).ToString(CultureInfo.InvariantCulture),
                    DirectionCodes[Mathf.Clamp(ratingDirection, 0, DirectionCodes.Length - 1)],
                    ratingUnexpected == 1 ? "oui" : "non", ratingComment, string.Join(" ", fmsValues.ToArray())
                };
                bool ok = logger.AppendRows("essais.csv", TrialHeader, new List<string[]> { row });
                SetStatus(ok ? "Essai " + trialNumber + " enregistré (essais.csv)." : "Attention : " + logger.LastError);
            }
            else
            {
                SetStatus("Essai " + trialNumber + " non enregistré. Ses événements restent dans evenements.csv.");
            }
            SetSeed(NewSeed());
            state = State.Setup;
        }

        void DrainRendererEvents()
        {
            if (renderer == null) return;
            StimEvent ev;
            while (renderer.Events.TryDequeue(out ev))
            {
                if (ev.Type == "fin") trialDuration = ev.TimeSec;
                AddEvent(ev.TimeSec, ev.Type, ev.Detail);
            }
        }

        void AddEvent(double t, string type, string detail)
        {
            if (isPreview) return;
            events.Add(new LoggedEvent { Time = t, Type = type, Detail = detail });
        }

        void VectionPress(double t)
        {
            vectionHeld = true;
            vectionPressTime = t;
            vectionCount++;
            if (vectionOnset < 0.0) vectionOnset = t;
            AddEvent(t, "vection_debut", "");
        }

        void VectionRelease(double t)
        {
            vectionHeld = false;
            double d = Math.Max(0.0, t - vectionPressTime);
            vectionTotal += d;
            AddEvent(t, "vection_fin", "duree_s=" + ResultsLogger.Num(d, 2));
        }

        void CommitFms(double t)
        {
            if (fmsInput.Length == 0) return;
            int v;
            if (int.TryParse(fmsInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 20)
            {
                fmsLast = v;
                if (v > fmsMax) fmsMax = v;
                fmsValues.Add(Mathf.RoundToInt((float)t) + "s=" + v);
                AddEvent(t, "fms", "valeur=" + v + (fmsPending ? " delai_reponse_s=" + ResultsLogger.Num(t - fmsPromptTime, 1) : " spontanee"));
                fmsPending = false;
            }
            else
            {
                SetStatus("Cote FMS invalide : entrez un nombre de 0 à 20.");
            }
            fmsInput = "";
        }

        static int DigitOf(KeyCode k)
        {
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return k - KeyCode.Alpha0;
            if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) return k - KeyCode.Keypad0;
            return -1;
        }

        // ------------------------------------------------------------------ clavier

        void HandleKeys(Event e)
        {
            if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None)
            {
                if (state == State.Running)
                {
                    double t = Time.realtimeSinceStartupAsDouble - trialStart;
                    if (e.keyCode == KeyCode.Space)
                    {
                        if (!vectionHeld) VectionPress(t);
                        e.Use();
                        return;
                    }
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                    {
                        CommitFms(t);
                        e.Use();
                        return;
                    }
                    if (e.keyCode == KeyCode.Backspace)
                    {
                        if (fmsInput.Length > 0) fmsInput = fmsInput.Substring(0, fmsInput.Length - 1);
                        e.Use();
                        return;
                    }
                    int d = DigitOf(e.keyCode);
                    if (d >= 0)
                    {
                        if (fmsInput.Length < 2) fmsInput += d.ToString(CultureInfo.InvariantCulture);
                        e.Use();
                        return;
                    }
                }
                if (e.keyCode == KeyCode.Escape && (state == State.Running || state == State.Countdown))
                {
                    pendingAction = UiAction.StopTrial;
                    e.Use();
                }
            }
            else if (e.type == EventType.KeyUp && e.keyCode == KeyCode.Space && state == State.Running)
            {
                if (vectionHeld) VectionRelease(Time.realtimeSinceStartupAsDouble - trialStart);
                e.Use();
            }
        }

        // ------------------------------------------------------------------ interface

        void EnsureStyles()
        {
            if (stylesReady) return;
            GUI.skin.label.fontSize = 15;
            GUI.skin.button.fontSize = 15;
            GUI.skin.textField.fontSize = 15;
            GUI.skin.toggle.fontSize = 15;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            wrapStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            boxStyle = new GUIStyle(GUI.skin.box) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            warnStyle = new GUIStyle(wrapStyle);
            warnStyle.normal.textColor = new Color(1f, 0.6f, 0.45f);
            stylesReady = true;
        }

        void OnGUI()
        {
            EnsureStyles();
            if (clearFocus)
            {
                GUIUtility.keyboardControl = 0;
                clearFocus = false;
            }
            HandleKeys(Event.current);

            float scale = Mathf.Clamp(Screen.height / 900f, 0.7f, 2.5f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;

            GUILayout.BeginArea(new Rect(20f, 14f, w - 40f, h - 28f));
            GUILayout.Label("Démo de vection auditive (son seulement)", titleStyle);
            GUILayout.Label("Sortie audio " + sampleRate + " Hz   •   session " + sessionId, smallStyle);
            GUILayout.Space(6f);
            switch (state)
            {
                case State.Loading: DrawLoading(); break;
                case State.Setup: DrawSetup(h); break;
                case State.Countdown: DrawCountdown(); break;
                case State.Running: DrawRunning(); break;
                case State.Rating: DrawRating(); break;
                default: DrawError(); break;
            }
            GUILayout.FlexibleSpace();
            DrawFooter();
            GUILayout.EndArea();
        }

        void DrawLoading()
        {
            GUILayout.Space(60f);
            GUILayout.Label("Préparation des sons... " + Mathf.RoundToInt(loadProgress * 100f) + " %", bigStyle);
        }

        void DrawError()
        {
            GUILayout.Space(40f);
            GUILayout.Label(errorMessage, warnStyle);
            if (GUILayout.Button("Réessayer", GUILayout.Width(200f), GUILayout.Height(40f))) pendingAction = UiAction.Retry;
        }

        void DrawSetup(float h)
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
            GUILayout.Space(4f);
            GUILayout.Label("Références. " + MethodCatalog.References(settings.Method), smallStyle);
            GUILayout.EndVertical();

            GUILayout.Space(24f);

            GUILayout.BeginVertical();
            GUILayout.Label("Réglages de la méthode", titleStyle);
            paramScroll = GUILayout.BeginScrollView(paramScroll, GUILayout.Height(Mathf.Max(170f, h * 0.36f)));
            DrawMethodParameters();
            GUILayout.EndScrollView();
            GUILayout.Space(8f);
            GUILayout.Label("Essai", titleStyle);
            DrawTrialParameters();
            GUILayout.Space(12f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Aperçu 15 s (non enregistré)", GUILayout.Height(44f), GUILayout.Width(270f))) pendingAction = UiAction.StartPreview;
            GUILayout.Space(12f);
            if (GUILayout.Button("Démarrer l'essai", GUILayout.Height(44f), GUILayout.Width(270f))) pendingAction = UiAction.StartTrial;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
        }

        void DrawMethodParameters()
        {
            StimulusSettings s = settings;
            s.DurationSec = Slider("Durée de l'essai", s.DurationSec, 30f, 300f, 10f, "s");
            switch (s.Method)
            {
                case MethodId.RotationContinue:
                case MethodId.ChampIncoherent:
                    s.RotationSpeedDegPerSec = Slider("Vitesse de rotation", s.RotationSpeedDegPerSec, 10f, 120f, 5f, "degrés par s");
                    s.RotationDirection = Choice(s.Method == MethodId.RotationContinue ? "La personne tourne vers" : "Sens de départ",
                                                 s.RotationDirection > 0 ? 1 : 0, new[] { "la gauche", "la droite" }) == 1 ? 1 : -1;
                    s.RampSec = Slider("Montée en vitesse", s.RampSec, 0f, 10f, 0.5f, "s");
                    break;
                case MethodId.ViragesAnnonces:
                case MethodId.ViragesImprevisibles:
                case MethodId.IndicesTrompeurs:
                    s.TurnAngleDeg = Slider("Angle de chaque virage", s.TurnAngleDeg, 30f, 180f, 15f, "degrés");
                    s.TurnDurationSec = Slider("Durée d'un virage", s.TurnDurationSec, 1f, 8f, 0.5f, "s");
                    if (s.Method == MethodId.ViragesImprevisibles)
                    {
                        s.RandomRestMinSec = Slider("Pause minimale", s.RandomRestMinSec, 1f, 15f, 0.5f, "s");
                        s.RandomRestMaxSec = Slider("Pause maximale", s.RandomRestMaxSec, 2f, 30f, 0.5f, "s");
                        if (s.RandomRestMaxSec < s.RandomRestMinSec) s.RandomRestMaxSec = s.RandomRestMinSec;
                    }
                    else
                    {
                        s.RegularRestSec = Slider("Pause entre les virages", s.RegularRestSec, 2f, 20f, 0.5f, "s");
                        s.CueLeadSec = Slider("Avance du bip", s.CueLeadSec, 0.5f, 4f, 0.5f, "s");
                    }
                    if (s.Method == MethodId.IndicesTrompeurs)
                        s.CueReliability = Slider("Bips suivis du bon virage", s.CueReliability * 100f, 0f, 100f, 10f, "%") / 100f;
                    break;
                case MethodId.DefilementLineaire:
                    s.LinearSpeed = Slider("Vitesse", s.LinearSpeed, 0.5f, 10f, 0.5f, "m par s");
                    s.LinearDirection = Choice("La personne", s.LinearDirection > 0 ? 0 : 1, new[] { "avance", "recule" }) == 0 ? 1 : -1;
                    break;
                case MethodId.Glissando:
                    s.SimpleSweep = Choice("Type de son", s.SimpleSweep ? 1 : 0, new[] { "Shepard-Risset", "Balayage simple" }) == 1;
                    s.GlissandoDirection = Choice("Sens", s.GlissandoDirection < 0 ? 0 : 1, new[] { "descendant", "montant" }) == 0 ? -1 : 1;
                    s.GlissandoOctavesPerMin = Slider("Vitesse", s.GlissandoOctavesPerMin, 2f, 24f, 1f, "octaves par min");
                    break;
                case MethodId.Controle:
                    s.ControlVariant = Choice("Variante", s.ControlVariant, new[] { "Sons immobiles", "Bruit rose" });
                    break;
            }
            if (s.IsSpatial)
            {
                if (s.Method != MethodId.DefilementLineaire)
                {
                    float minSources = s.Method == MethodId.ChampIncoherent ? 2f : 1f;
                    s.SourceCount = Mathf.RoundToInt(Slider("Nombre de sons autour", s.SourceCount, minSources, 4f, 1f, ""));
                }
                s.ReverbAmount = Slider("Réverbération", s.ReverbAmount, 0f, 0.6f, 0.05f, "");
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Graine aléatoire", GUILayout.Width(LabelWidth));
            seedText = GUILayout.TextField(seedText, 7, GUILayout.Width(110f));
            int typed;
            if (int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out typed) && typed > 0) s.Seed = typed;
            if (GUILayout.Button("Nouvelle", GUILayout.Width(110f))) pendingAction = UiAction.NewSeed;
            GUILayout.EndHorizontal();
        }

        void DrawTrialParameters()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Code du participant", GUILayout.Width(LabelWidth));
            participant = GUILayout.TextField(participant, 24, GUILayout.Width(200f));
            GUILayout.EndHorizontal();
            fmsIntervalIndex = Choice("Demander la cote FMS", fmsIntervalIndex, FmsIntervalLabels);
            settings.Output = (OutputMode)Choice("Écoute", (int)settings.Output, new[] { "Casque (binaural)", "Haut-parleurs" });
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
        }

        void DrawCountdown()
        {
            double left = CountdownSec - (Time.realtimeSinceStartupAsDouble - countdownStart);
            GUILayout.Space(40f);
            GUILayout.Label("L'essai " + trialNumber + " commence dans " + Mathf.Max(1, Mathf.CeilToInt((float)left)) + " s", bigStyle);
            GUILayout.Space(20f);
            GUILayout.Label("Demandez à la personne de fermer les yeux et de rester immobile. "
                            + "Elle maintient la barre ESPACE enfoncée tant qu'elle sent qu'elle bouge, et la relâche dès que ça s'arrête.",
                            wrapStyle);
            GUILayout.Label("Dans l'éditeur Unity, cliquez d'abord dans la fenêtre Game pour que le clavier soit reçu.", smallStyle);
            GUILayout.Space(20f);
            if (GUILayout.Button("Annuler (Échap)", GUILayout.Height(40f), GUILayout.Width(220f))) pendingAction = UiAction.StopTrial;
        }

        void DrawRunning()
        {
            double t = Time.realtimeSinceStartupAsDouble - trialStart;
            float total = trialSettings.DurationSec;
            bool stopping = renderer != null && renderer.StopRequested;
            GUILayout.Label((isPreview ? "Aperçu   •   " : "Essai " + trialNumber + "   •   ") + MethodCatalog.Name(trialSettings.Method), titleStyle);
            GUILayout.Label(TimeText(Math.Min(t, total)) + " / " + TimeText(total) + (stopping ? "   (arrêt en cours)" : ""),
                            bigStyle, GUILayout.Height(70f));

            Color old = GUI.backgroundColor;
            GUI.backgroundColor = vectionHeld ? new Color(0.2f, 0.85f, 0.3f) : new Color(0.4f, 0.4f, 0.4f);
            GUILayout.Box(vectionHeld ? "VECTION   (la personne sent qu'elle bouge)" : "Pas de vection signalée   (ESPACE relâchée)",
                          boxStyle, GUILayout.Height(70f), GUILayout.ExpandWidth(true));
            double held = vectionTotal + (vectionHeld ? t - vectionPressTime : 0.0);
            GUILayout.Label("Appuis " + vectionCount + "   •   durée totale " + ResultsLogger.Num(held, 1) + " s   •   premier appui "
                            + (vectionOnset >= 0.0 ? ResultsLogger.Num(vectionOnset, 1) + " s" : "aucun"), wrapStyle);
            GUILayout.Space(10f);

            GUI.backgroundColor = fmsPending ? new Color(1f, 0.8f, 0.2f) : new Color(0.4f, 0.4f, 0.4f);
            string fmsText = fmsPending
                ? "Cote FMS demandée. Tapez 0 à 20 puis Entrée.   " + (fmsInput.Length > 0 ? fmsInput : "_")
                : "Dernière cote FMS " + (fmsLast >= 0 ? fmsLast.ToString(CultureInfo.InvariantCulture) : "aucune")
                  + (fmsInput.Length > 0 ? "   (saisie " + fmsInput + ")" : "");
            GUILayout.Box(fmsText, boxStyle, GUILayout.Height(56f), GUILayout.ExpandWidth(true));
            GUI.backgroundColor = old;

            GUILayout.Space(10f);
            GUILayout.Label("ESPACE (maintenir) = la personne sent qu'elle bouge   •   chiffres puis Entrée = cote FMS "
                            + "(0 aucun malaise, 20 malaise sévère)   •   Échap = arrêt avec un fondu de 2 s", smallStyle);
            GUILayout.Space(8f);
            if (GUILayout.Button(isPreview ? "Arrêter l'aperçu (Échap)" : "Arrêter l'essai (Échap)", GUILayout.Height(40f), GUILayout.Width(260f)))
                pendingAction = UiAction.StopTrial;
        }

        void DrawRating()
        {
            GUILayout.Label("Fin de l'essai " + trialNumber + "   •   " + MethodCatalog.Name(trialSettings.Method)
                            + (stoppedEarly ? "   (arrêt anticipé)" : ""), titleStyle);
            GUILayout.Label("Vection signalée " + vectionCount + " fois, " + ResultsLogger.Num(vectionTotal, 1) + " s au total, premier appui "
                            + (vectionOnset >= 0.0 ? "à " + ResultsLogger.Num(vectionOnset, 1) + " s" : "aucun")
                            + ".   FMS maximale " + (fmsMax >= 0 ? fmsMax.ToString(CultureInfo.InvariantCulture) : "non mesurée") + ".", wrapStyle);
            GUILayout.Space(10f);
            GUILayout.Label("Questions à poser à la personne", titleStyle);
            ratingIntensity = Slider("Intensité de la vection (0 à 10)", ratingIntensity, 0f, 10f, 1f, "");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Direction du mouvement perçu", GUILayout.Width(LabelWidth));
            ratingDirection = GUILayout.SelectionGrid(ratingDirection, DirectionChoices, 4, GUILayout.Width(680f));
            GUILayout.EndHorizontal();
            ratingUnexpected = Choice("Mouvement inattendu ressenti ?", ratingUnexpected, new[] { "Non", "Oui" });
            ratingFmsFinal = Slider("Malaise final (FMS, 0 à 20)", ratingFmsFinal, 0f, 20f, 1f, "");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Commentaire", GUILayout.Width(LabelWidth));
            ratingComment = GUILayout.TextField(ratingComment, 300, GUILayout.Width(680f));
            GUILayout.EndHorizontal();
            GUILayout.Space(14f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Enregistrer l'essai", GUILayout.Height(44f), GUILayout.Width(270f))) pendingAction = UiAction.SaveRating;
            GUILayout.Space(12f);
            if (GUILayout.Button("Ne pas enregistrer", GUILayout.Height(44f), GUILayout.Width(270f))) pendingAction = UiAction.DiscardRating;
            GUILayout.EndHorizontal();
        }

        void DrawFooter()
        {
            if (audioSilent && state != State.Loading)
            {
                GUILayout.Label("Aucun son ne sort. Vérifiez qu'une sortie audio est branchée, puis que « Disable Unity Audio » "
                                + "est décoché (Edit > Project Settings > Audio).", warnStyle);
            }
            if (statusVisible) GUILayout.Label(status, wrapStyle);
            GUILayout.Label(logger.IsReady ? "Résultats enregistrés dans " + logger.Folder
                                           : "Aucun dossier de résultats accessible en écriture (" + logger.LastError + ")", smallStyle);
            if (!Application.isEditor && state == State.Setup)
            {
                if (GUILayout.Button("Quitter", GUILayout.Width(120f))) pendingAction = UiAction.Quit;
            }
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
