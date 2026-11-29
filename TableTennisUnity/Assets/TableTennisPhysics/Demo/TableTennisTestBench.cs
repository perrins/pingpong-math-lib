using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TableTennisPhysics.Demo
{
    /// <summary>
    /// Interactive test bench for the physics engine. It builds itself at startup: a
    /// regulation table, net, ball and bat, with every control in one panel on the left.
    ///
    /// Experiments: a guided set of shots, each played in real time, that states a physical
    /// claim, measures it and marks it PASS or FAIL. Manual shots: set up your own.
    ///
    /// View: drag in the 3D view to orbit, right-drag to pan, scroll to zoom.
    ///
    /// Lines: orange = where the ball went, white = where the engine predicted it would go,
    /// grey = where the same shot would have gone with no spin.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class TableTennisTestBench : MonoBehaviour
    {
        public enum Mode { PlacedShot, RawLaunch, DropTest, BatSwing, Rally }

        [Tooltip("Optional. A temporary one is created if left empty.")]
        public TableTennisPhysicsSettings settings;

        public Mode mode = Mode.BatSwing;

        [Header("Spin given to the ball at launch (not used by bat swings)")]
        [Range(-9000f, 9000f)] public float topspinRpm = 3000f;
        [Range(-6000f, 6000f)] public float sidespinRpm = 0f;

        [Header("Placed shot")]
        [Range(0.3f, 1.2f)] public float flightTime = 0.55f;
        [Range(-0.7f, 0.7f)] public float targetX = 0f;
        [Range(0.15f, 1.3f)] public float targetZ = 0.75f;
        [Range(0.05f, 0.6f)] public float startHeight = 0.3f;

        [Header("Raw launch")]
        [Range(2f, 30f)] public float speed = 8f;
        [Range(-20f, 45f)] public float elevationDeg = 14f;

        [Header("Drop test")]
        [Range(0.1f, 1f)] public float dropHeight = 0.3f;

        [Header("Bat swing")]
        [Range(0f, 15f)] public float batSpeed = 2.5f;
        [Range(-8f, 8f)] public float batBrush = 7f;
        [Range(-8f, 8f)] public float batSide = 0f;
        [Range(-45f, 60f)] public float batTiltDeg = -10f;
        [Tooltip("How fast the wrist turns the bat through contact, in degrees per second. The bat pivots at the grip, so this adds blade speed on top of the arm swing.")]
        [Range(0f, 1500f)] public float batWristSnap = 0f;

        [Header("Playback")]
        [Range(0.05f, 1f)] public float playbackSpeed = 1f;
        public bool autoRepeat = true;

        private const float TableHeight = 0.76f;
        private const float TableLength = 2.74f;
        private const float TableWidth = 1.525f;
        private const float NetHeight = 0.1525f;
        private const float SwingDuration = 0.3f;
        private const float SwingHitTime = 0.16f;
        private const float PanelWidth = 430f;
        private const float TrailSeconds = 0.35f;
        private const int BatLayer = 2; // "Ignore Raycast": lets predictions pass through the bat

        private static readonly string[] ModeNames = { "Placed shot", "Raw launch", "Drop test", "Bat swing", "Rally (2 players)" };

        // ------------------------------------------------------------------ per-shot measurements

        private class ShotRecord
        {
            public bool hitByBat;
            public float launchSpeed, launchTopspin, launchSidespin;
            public bool hasGhost;
            public Vector3 ghostLanding;      // where the same shot lands with no spin
            public Vector3 predictedLanding;  // where the engine predicted this shot lands
            public bool landed;
            public TableTennisSurface.Kind landingKind;
            public Vector3 landing;
            public float speedBeforeLanding, forwardBeforeLanding, forwardAfterLanding;
            public float reboundApex;         // highest point after the first bounce, metres above the table
            public float missFromTarget = float.NaN;
            public int rallyShots, rallyFaults;
            public float rallyFirstSpeed, rallyLastSpeed, rallyFirstTime, rallyLastTime;

            public bool In { get { return landed && landingKind == TableTennisSurface.Kind.Table && landing.z > 0f; } }
        }

        private class Experiment
        {
            public string name;
            public string claim;
            public Action[] shots;
            public Func<ShotRecord[], string> measure; // returns the measured text and sets passed
            public bool passed;
            public bool done;
            public string measured = "";
        }

        private TableTennisBall _ball;
        private Transform _bat;
        private TableTennisSurface _batSurface;
        private TableTennisRally _rally;
        private int _rallyPathVersion = -1;
        private int _rallyShotGoal;
        private float _rallyPeakSpeed;

        // Shot library: one automatically generated test per shot.
        private class ShotTest
        {
            public TableTennisShot shot;
            public bool selected, done, passed;
            public string measured = "";
        }

        private readonly List<ShotTest> _shotTests = new List<ShotTest>();
        private readonly Queue<int> _shotQueue = new Queue<int>();
        private readonly bool[] _familyOpen = new bool[6];
        private readonly List<string> _comboLog = new List<string>();
        private int _activeShotTest = -1;
        private ShotOutcome _testedOutcome;
        private bool _comboRunning;
        private bool _proveShots;
        private int _rallyTestShots;
        private float _startStyle = -1f;
        private bool _rallyTestSpeedUp = true;
        private Transform _targetMarker;
        private LineRenderer _actualLine, _predictedLine, _ghostLine;
        private Camera _camera;
        private TableTennisTuningPanel _tuningPanel;
        private Material _surfaceMaterial, _lineMaterial;

        private readonly List<Vector3> _trail = new List<Vector3>();
        private readonly List<Vector3> _scratch = new List<Vector3>();
        private readonly List<string> _log = new List<string>();
        private readonly List<Experiment> _experiments = new List<Experiment>();

        private ShotRecord _shot = new ShotRecord();
        private Vector3 _batVelocity;
        private Vector3 _batGrip;      // where the hand holds the bat
        private float _batAngle;       // current bat angle in degrees, driven by the wrist
        private const float GripToBlade = 0.13f;
        private Vector3 _velocityBeforeStep;
        private float _shotTime, _landedTime, _pauseUntil;
        private bool _pendingLaunchCapture;
        private bool _shotFinished;
        private bool _trailDirty;
        private float _savedFixedDeltaTime;
        private string _verdict = "";

        private int _activeExperiment = -1;   // -1 = manual shots
        private int _activeShot;
        private bool _tour;
        private ShotRecord[] _records;

        private string _proveFile, _screenshotFile;
        private bool _proveDone;

        // camera orbit
        private float _yaw = -55f, _pitch = 22f, _distance = 4.4f;
        private Vector3 _pivot = new Vector3(0f, 0.85f, 0f);
        private bool _dragInView;

        private Vector2 _panelScroll;
        private GUIStyle _wrap, _heading, _foldout;
        private Texture2D _panelBackground;
        private int _startExperiment = -1;

        /// <summary>Starts the bench automatically in any scene that has no ball in it.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (SceneManager.GetActiveScene().name.StartsWith("InitTestScene")) return; // Unity test runner
            if (FindAnyObjectByType<TableTennisBall>() != null) return;
            if (FindAnyObjectByType<TableTennisTestBench>() != null) return;
            new GameObject("Table Tennis Test Bench").AddComponent<TableTennisTestBench>();
        }

        // ------------------------------------------------------------------ setup

        private void Start()
        {
            if (settings == null) settings = ScriptableObject.CreateInstance<TableTennisPhysicsSettings>();
            _surfaceMaterial = Resources.Load<Material>("BenchSurface");
            _lineMaterial = Resources.Load<Material>("BenchLine");

            BuildTable();
            BuildBall();
            BuildBat();

            _actualLine = MakeLine("Ball trail", new Color(1f, 0.55f, 0.05f), 0.014f);
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.55f, 0.05f), 0f), new GradientColorKey(new Color(1f, 0.7f, 0.2f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.25f, 0.5f), new GradientAlphaKey(0.9f, 1f) });
            _actualLine.colorGradient = fade;
            _actualLine.widthCurve = AnimationCurve.Linear(0f, 0.15f, 1f, 1f); // a fraction of the width below
            _actualLine.widthMultiplier = 0.014f;
            _actualLine.numCapVertices = 3;
            _predictedLine = MakeLine("Predicted path", new Color(1f, 1f, 1f, 0.85f), 0.004f);
            _ghostLine = MakeLine("No-spin path", new Color(0.55f, 0.6f, 0.65f, 0.9f), 0.004f);

            _tuningPanel = gameObject.AddComponent<TableTennisTuningPanel>();
            _tuningPanel.settings = settings;
            _tuningPanel.drawWindow = false;

            _camera = Camera.main;
            if (_camera == null)
            {
                GameObject cameraObject = new GameObject("Main Camera");
                cameraObject.tag = "MainCamera";
                _camera = cameraObject.AddComponent<Camera>();
            }
            _camera.orthographic = false;
            _camera.fieldOfView = 40f;
            _camera.nearClipPlane = 0.05f;
            _camera.backgroundColor = new Color(0.11f, 0.12f, 0.14f);
            _camera.clearFlags = CameraClearFlags.SolidColor;
            if (FindAnyObjectByType<Light>() == null)
            {
                Light sun = new GameObject("Light").AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            }

            // 100 physics steps a second (400 with the engine's substeps) keeps the drawn paths smooth.
            _savedFixedDeltaTime = Time.fixedDeltaTime;
            Time.fixedDeltaTime = 0.01f;

            DefineExperiments();
            BuildShotTests();
            Physics.SyncTransforms();

            // Command line options for the standalone app:
            //   -prove <file>       run every experiment once (fast), write the results, quit
            //   -screenshot <file>  with -prove: save a screenshot before quitting;
            //                       alone: save one after a couple of seconds and quit
            //   -view <0-3>         camera preset: angled, side, top, behind
            //   -experiment <n>     start on one experiment instead of running them all
            //   -rally <shots>      with -prove: play one long rally (fast), write the outcome, quit
            //   -style <0-1>        style slider value for -rally (2 = the Valve Index VR preset)
            //   -speedup <0|1>      whether the -rally test gets faster every shot (default 1)
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-prove") _proveFile = args[i + 1];
                else if (args[i] == "-screenshot") _screenshotFile = args[i + 1];
                else if (args[i] == "-view")
                {
                    int view;
                    if (int.TryParse(args[i + 1], out view)) SetView(view);
                }
                else if (args[i] == "-rally") int.TryParse(args[i + 1], out _rallyTestShots);
                else if (args[i] == "-style") float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out _startStyle);
                else if (args[i] == "-speedup") _rallyTestSpeedUp = args[i + 1] != "0";
                else if (args[i] == "-experiment")
                {
                    int number;
                    if (int.TryParse(args[i + 1], out number)) _startExperiment = Mathf.Clamp(number, 1, _experiments.Count) - 1;
                }
            }
            if (_proveFile != null) playbackSpeed = 1f;
            else if (_screenshotFile != null) StartCoroutine(ScreenshotAndQuit(2.2f));

            ApplyCamera();
            if (_rallyTestShots > 0)
            {
                if (_startStyle >= 0f) settings.style = Mathf.Clamp01(_startStyle);
                mode = Mode.Rally;
                _rally.speedUpPercent = 3f;
                _rally.speedUp = _rallyTestSpeedUp;
                if (_startStyle > 1.5f) { settings.vrProfile = true; settings.ApplyVrTiming(); }
                Fire();
            }
            else if (_startExperiment >= 0) StartExperiment(_startExperiment);
            else if (_proveFile != null) RunAllExperiments();
            else
            {
                // Normal start: two players rallying at an ordinary pace.
                _rally.speedUp = false;
                StartRandomMatch();
            }
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
            if (_savedFixedDeltaTime > 0f) Time.fixedDeltaTime = _savedFixedDeltaTime;
        }

        private void BuildTable()
        {
            Color blue = new Color(0.07f, 0.22f, 0.47f);
            Color white = new Color(0.93f, 0.93f, 0.93f);
            MakeBox("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(12f, 0.1f, 12f),
                new Color(0.3f, 0.2f, 0.17f), TableTennisSurface.Kind.Floor, true);
            MakeBox("Table", new Vector3(0f, TableHeight - 0.015f, 0f), new Vector3(TableWidth, 0.03f, TableLength),
                blue, TableTennisSurface.Kind.Table, true);
            MakeBox("Net", new Vector3(0f, TableHeight + NetHeight * 0.5f, 0f), new Vector3(1.83f, NetHeight, 0.005f),
                new Color(0.85f, 0.85f, 0.85f), TableTennisSurface.Kind.Net, true);

            // Markings and legs are visual only.
            float y = TableHeight + 0.0006f;
            MakeBox("Centre line", new Vector3(0f, y, 0f), new Vector3(0.004f, 0.001f, TableLength), white, 0, false);
            MakeBox("Edge left", new Vector3(-TableWidth * 0.5f + 0.01f, y, 0f), new Vector3(0.02f, 0.001f, TableLength), white, 0, false);
            MakeBox("Edge right", new Vector3(TableWidth * 0.5f - 0.01f, y, 0f), new Vector3(0.02f, 0.001f, TableLength), white, 0, false);
            MakeBox("Edge near", new Vector3(0f, y, -TableLength * 0.5f + 0.01f), new Vector3(TableWidth, 0.001f, 0.02f), white, 0, false);
            MakeBox("Edge far", new Vector3(0f, y, TableLength * 0.5f - 0.01f), new Vector3(TableWidth, 0.001f, 0.02f), white, 0, false);
            for (int i = 0; i < 4; i++)
            {
                float x = (i % 2 == 0 ? -1f : 1f) * (TableWidth * 0.5f - 0.15f);
                float z = (i < 2 ? -1f : 1f) * (TableLength * 0.5f - 0.3f);
                MakeBox("Leg", new Vector3(x, (TableHeight - 0.03f) * 0.5f, z), new Vector3(0.05f, TableHeight - 0.03f, 0.05f),
                    new Color(0.15f, 0.15f, 0.17f), 0, false);
            }

            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = "Target";
            RemoveCollider(marker);
            marker.transform.localScale = new Vector3(0.09f, 0.0008f, 0.09f);
            Paint(marker, new Color(1f, 0.9f, 0.2f));
            _targetMarker = marker.transform;
        }

        private void BuildBall()
        {
            GameObject ballObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ballObject.name = "Ball";
            RemoveCollider(ballObject); // the ball does its own collision
            ballObject.transform.localScale = Vector3.one * (settings.ballRadius * 2f);
            Paint(ballObject, new Color(1f, 0.55f, 0.05f));
            _ball = ballObject.AddComponent<TableTennisBall>();
            _ball.settings = settings;
            _ball.predictionMask = ~(1 << BatLayer);
            _ball.Bounced += OnBounced;
        }

        private void BuildBat()
        {
            // The hitting face looks along the bat's local +Z.
            GameObject bat = new GameObject("Bat");
            bat.layer = BatLayer;
            bat.AddComponent<BoxCollider>().size = new Vector3(0.15f, 0.16f, 0.012f);
            _batSurface = bat.AddComponent<TableTennisSurface>();
            _batSurface.kind = TableTennisSurface.Kind.Racket;
            _batSurface.trackMotion = true;
            _batSurface.aimTarget = _targetMarker;
            _bat = bat.transform;

            AddBatVisuals(_bat, new Color(0.78f, 0.08f, 0.08f));
            bat.SetActive(false);

            // Two more bats, with no colliders, for the computer players in Rally mode.
            _rally = gameObject.AddComponent<TableTennisRally>();
            _rally.ball = _ball;
            _rally.batNear = new GameObject("Player 1 bat").transform;
            _rally.batFar = new GameObject("Player 2 bat").transform;
            AddBatVisuals(_rally.batNear, new Color(0.78f, 0.08f, 0.08f));
            AddBatVisuals(_rally.batFar, new Color(0.1f, 0.1f, 0.12f));
            _rally.bodyNear = BuildPlayer("Player 1", new Color(0.75f, 0.2f, 0.2f));
            _rally.bodyFar = BuildPlayer("Player 2", new Color(0.2f, 0.35f, 0.75f));
            _rally.armNear = BuildArm("Player 1 arm", new Color(0.75f, 0.2f, 0.2f));
            _rally.armFar = BuildArm("Player 2 arm", new Color(0.2f, 0.35f, 0.75f));
            _rally.Stop();
        }

        /// <summary>A simple standing figure (visual only). Its origin is on the floor.</summary>
        private Transform BuildPlayer(string name, Color shirt)
        {
            Transform player = new GameObject(name).transform;

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            RemoveCollider(body);
            body.transform.SetParent(player, false);
            body.transform.localPosition = new Vector3(0f, 0.72f, 0f);
            body.transform.localScale = new Vector3(0.36f, 0.72f, 0.24f);
            Paint(body, shirt);

            GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            RemoveCollider(head);
            head.transform.SetParent(player, false);
            head.transform.localPosition = new Vector3(0f, 1.57f, 0f);
            head.transform.localScale = Vector3.one * 0.22f;
            Paint(head, new Color(0.87f, 0.68f, 0.55f));
            return player;
        }

        /// <summary>Upper arm, forearm and hand (visual only); the rally poses them every step.</summary>
        private Transform[] BuildArm(string name, Color sleeve)
        {
            Color skin = new Color(0.87f, 0.68f, 0.55f);
            GameObject upper = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            upper.name = name + " (upper)";
            Paint(upper, sleeve);
            GameObject fore = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fore.name = name + " (forearm)";
            Paint(fore, skin);
            GameObject hand = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hand.name = name + " (hand)";
            hand.transform.localScale = Vector3.one * 0.085f;
            Paint(hand, skin);
            foreach (GameObject part in new[] { upper, fore, hand }) RemoveCollider(part);
            return new[] { upper.transform, fore.transform, hand.transform };
        }

        private void AddBatVisuals(Transform bat, Color rubber)
        {
            GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            blade.name = "Blade";
            RemoveCollider(blade);
            blade.transform.SetParent(bat, false);
            blade.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            blade.transform.localScale = new Vector3(0.15f, 0.005f, 0.16f);
            Paint(blade, rubber);

            GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            handle.name = "Handle";
            RemoveCollider(handle);
            handle.transform.SetParent(bat, false);
            handle.transform.localPosition = new Vector3(0f, -0.125f, 0f);
            handle.transform.localScale = new Vector3(0.028f, 0.1f, 0.022f);
            Paint(handle, new Color(0.72f, 0.52f, 0.3f));
        }

        // ------------------------------------------------------------------ experiments

        private void DefineExperiments()
        {
            Add("Regulation bounce",
                "Dropped from 30 cm, a ball must rebound about 23 cm (the ITTF equipment rule).",
                new Action[] { () => { Style(0f); SetDrop(0.30f); } },
                r =>
                {
                    float cm = r[0].reboundApex * 100f;
                    return Verdict(cm > 20f && cm < 26f, "rebounded " + cm.ToString("0.0") + " cm");
                });

            Add("Topspin loop",
                "Brushing up the back of the ball gives topspin. It dips in flight, so it lands shorter than the same shot with no spin (grey line).",
                new Action[] { () => { Style(0f); SetBat(0.30f, -10f, 2.5f, 7f, 0f); } },
                r =>
                {
                    float shorter = (r[0].ghostLanding.z - r[0].landing.z) * 100f;
                    return Verdict(r[0].launchTopspin > 1500f && r[0].In && shorter > 15f,
                        r[0].launchTopspin.ToString("0") + " rpm topspin off the bat, landed " + shorter.ToString("0") +
                        " cm shorter than no spin" + (r[0].In ? "" : " (missed the table)"));
                });

            Add("Backspin chop",
                "Chopping down under the ball gives backspin. It floats, so it carries further than the same shot with no spin (grey line).",
                new Action[] { () => { Style(0f); SetBat(0.45f, -40f, 7f, -4f, 0f); } },
                r =>
                {
                    float longer = (r[0].landing.z - r[0].ghostLanding.z) * 100f;
                    return Verdict(r[0].launchTopspin < -1000f && r[0].In && longer > 8f,
                        (-r[0].launchTopspin).ToString("0") + " rpm backspin off the bat, carried " + longer.ToString("0") +
                        " cm further than no spin" + (r[0].In ? "" : " (missed the table)"));
                });

            Add("Spin changes the bounce",
                "Two identical placed shots, one with topspin and one with backspin. Topspin kicks forward off the table; backspin checks up.",
                new Action[]
                {
                    () => { Style(0f); SetPlaced(0f, 0.8f, 0.6f, 3500f, 0f); },
                    () => { Style(0f); SetPlaced(0f, 0.8f, 0.6f, -3500f, 0f); },
                },
                r =>
                {
                    float top = Kept(r[0]), back = Kept(r[1]);
                    return Verdict(top > back + 15f,
                        "forward speed kept through the bounce: topspin " + top.ToString("0") + "%, backspin " + back.ToString("0") + "%");
                });

            Add("Sidespin curve",
                "Swinging the bat across the ball gives sidespin, and the ball curves sideways away from the no-spin path (grey line).",
                new Action[] { () => { Style(0f); SetBat(0.30f, -30f, 3f, 1f, 4f); } },
                r =>
                {
                    float curve = (r[0].landing.x - r[0].ghostLanding.x) * 100f;
                    bool rightDirection = curve * r[0].launchSidespin > 0f; // positive sidespin curves right
                    return Verdict(Mathf.Abs(r[0].launchSidespin) > 500f && Mathf.Abs(curve) > 5f && rightDirection,
                        Mathf.Abs(r[0].launchSidespin).ToString("0") + " rpm sidespin, curved " + Mathf.Abs(curve).ToString("0") +
                        " cm to the " + (curve > 0f ? "right" : "left"));
                });

            Add("Flat drive and air drag",
                "A flat hit puts almost no spin on the ball, and air drag takes speed off a 2.7 g ball very quickly.",
                new Action[] { () => { Style(0f); SetBat(0.45f, -10f, 6f, 0f, 0f); } },
                r =>
                {
                    float lost = (1f - r[0].speedBeforeLanding / Mathf.Max(r[0].launchSpeed, 0.01f)) * 100f;
                    return Verdict(Mathf.Abs(r[0].launchTopspin) < 500f && lost > 10f && r[0].landed,
                        "left the bat at " + r[0].launchSpeed.ToString("0.0") + " m/s with " + r[0].launchTopspin.ToString("0") +
                        " rpm, arrived at " + r[0].speedBeforeLanding.ToString("0.0") + " m/s (" + lost.ToString("0") + "% lost)");
                });

            Add("Prediction matches reality",
                "The engine predicts the flight in advance (white line). A placed shot with topspin and sidespin must land on its target.",
                new Action[] { () => { Style(0f); SetPlaced(0.3f, 0.9f, 0.55f, 3000f, 1500f); } },
                r =>
                {
                    float predicted = Flat(r[0].landing - r[0].predictedLanding) * 100f;
                    return Verdict(r[0].In && r[0].missFromTarget < 0.03f && predicted < 3f,
                        "landed " + (r[0].missFromTarget * 100f).ToString("0.0") + " cm from the target and " +
                        predicted.ToString("0.0") + " cm from the predicted spot");
                });

            Add("Realistic vs arcade",
                "The same topspin loop played at both ends of the style slider. Arcade exaggerates spin, so the dip is bigger.",
                new Action[]
                {
                    () => { Style(0f); SetBat(0.30f, -10f, 2.5f, 7f, 0f); },
                    () => { Style(1f); SetBat(0.30f, -10f, 2.5f, 7f, 0f); },
                },
                r =>
                {
                    float real = (r[0].ghostLanding.z - r[0].landing.z) * 100f;
                    float arcade = (r[1].ghostLanding.z - r[1].landing.z) * 100f;
                    return Verdict(arcade > real + 10f,
                        "topspin dip: realistic " + real.ToString("0") + " cm, arcade " + arcade.ToString("0") + " cm");
                });

            Add("Aim assist",
                "The same swing aimed away from the target. Realistic physics misses; arcade aim assist steers the ball toward the target.",
                new Action[]
                {
                    () => { Style(0f); SetBat(0.30f, -10f, 2.5f, 7f, 0f); targetX = 0.45f; targetZ = 0.6f; },
                    () => { Style(1f); SetBat(0.30f, -10f, 2.5f, 7f, 0f); targetX = 0.45f; targetZ = 0.6f; },
                },
                r =>
                {
                    float real = r[0].missFromTarget * 100f, arcade = r[1].missFromTarget * 100f;
                    return Verdict(r[1].In && arcade < real * 0.5f,
                        "distance from target: realistic " + real.ToString("0") + " cm, arcade " + arcade.ToString("0") + " cm");
                });

            Add("Wrist snap adds pace",
                "The same flat drive twice: arm only, then with the wrist turning the bat through contact. The wrist adds blade speed, so the ball leaves faster.",
                new Action[]
                {
                    () => { Style(0f); SetBat(0.45f, -10f, 5f, 0f, 0f); },
                    () => { Style(0f); SetBat(0.45f, -10f, 5f, 0f, 0f); batWristSnap = 700f; },
                },
                r =>
                {
                    float gain = (r[1].launchSpeed / Mathf.Max(r[0].launchSpeed, 0.01f) - 1f) * 100f;
                    return Verdict(r[0].hitByBat && r[1].hitByBat && gain > 10f,
                        "ball speed off the bat: arm only " + r[0].launchSpeed.ToString("0.0") + " m/s, with wrist " +
                        r[1].launchSpeed.ToString("0.0") + " m/s (+" + gain.ToString("0") + "%)");
                });

            Add("Rally, faster and faster",
                "Two players rally, working through every kind of shot to alternating sides. Every shot is returned, and each is quicker than the last.",
                new Action[] { () => { Style(0f); SetRally(1f, 4f, 16); } },
                r =>
                {
                    return Verdict(r[0].rallyShots >= 16 && r[0].rallyFaults == 0 && r[0].rallyLastSpeed > r[0].rallyFirstSpeed * 1.2f,
                        r[0].rallyShots + " shots in a row, " + r[0].rallyFaults + " faults; pace " +
                        r[0].rallyFirstTime.ToString("0.00") + "x down to " + r[0].rallyLastTime.ToString("0.00") + "x of normal flight time, ball speed " +
                        r[0].rallyFirstSpeed.ToString("0.0") + " up to " + r[0].rallyLastSpeed.ToString("0.0") + " m/s");
                });
        }

        private void SetRally(float startTime, float fasterPercent, int shots)
        {
            mode = Mode.Rally;
            _rally.pace = startTime;
            _rally.shotPool.Clear();
            _rally.playToWin = false;   // this experiment works through every shot in turn
            _rally.speedUp = true;
            _rally.speedUpPercent = fasterPercent;
            _rally.seed = 1;
            _rallyShotGoal = shots;
        }

        private bool _verdictPassed;

        private string Verdict(bool passed, string measured)
        {
            _verdictPassed = passed;
            return measured;
        }

        private void Add(string name, string claim, Action[] shots, Func<ShotRecord[], string> measure)
        {
            _experiments.Add(new Experiment { name = name, claim = claim, shots = shots, measure = measure });
        }

        private static float Kept(ShotRecord r)
        {
            return r.forwardAfterLanding / Mathf.Max(r.forwardBeforeLanding, 0.01f) * 100f;
        }

        private static float Flat(Vector3 v)
        {
            v.y = 0f;
            return v.magnitude;
        }

        private void Style(float style) { settings.style = style; }

        private void SetDrop(float height)
        {
            mode = Mode.DropTest; dropHeight = height; topspinRpm = 0f; sidespinRpm = 0f;
        }

        private void SetPlaced(float x, float z, float time, float topspin, float sidespin)
        {
            mode = Mode.PlacedShot; targetX = x; targetZ = z; flightTime = time;
            topspinRpm = topspin; sidespinRpm = sidespin; startHeight = 0.3f;
        }

        private void SetBat(float height, float tilt, float forward, float brush, float side)
        {
            mode = Mode.BatSwing; startHeight = height; batTiltDeg = tilt;
            batSpeed = forward; batBrush = brush; batSide = side; batWristSnap = 0f;
            topspinRpm = 0f; sidespinRpm = 0f; targetX = 0f; targetZ = 0.75f;
        }

        private void RunAllExperiments()
        {
            foreach (Experiment experiment in _experiments)
            {
                experiment.done = false;
                experiment.measured = "";
            }
            _tour = true;
            StartExperiment(0);
        }

        private void StartExperiment(int index)
        {
            _activeExperiment = index;
            _activeShot = 0;
            _records = new ShotRecord[_experiments[index].shots.Length];
            _experiments[index].shots[0]();
            Fire();
        }

        /// <summary>Called when the current shot has played out.</summary>
        private void OnShotFinished()
        {
            if (_activeExperiment < 0)
            {
                if (autoRepeat) Fire();
                return;
            }

            Experiment experiment = _experiments[_activeExperiment];
            _records[_activeShot] = _shot;
            _activeShot++;
            if (_activeShot < experiment.shots.Length)
            {
                experiment.shots[_activeShot]();
                Fire();
                return;
            }

            experiment.measured = experiment.measure(_records);
            experiment.passed = _verdictPassed;
            experiment.done = true;

            if (_tour && _activeExperiment + 1 < _experiments.Count)
            {
                StartExperiment(_activeExperiment + 1);
            }
            else if (_tour && _proveFile != null && !_proveDone)
            {
                _proveDone = true;
                _proveShots = true;
                TestShots(false);
            }
            else if (autoRepeat)
            {
                // Keep the show running: loop the tour, or replay the chosen experiment.
                if (_tour) StartExperiment(0);
                else StartExperiment(_activeExperiment);
            }
        }

        private void WriteResults()
        {
            using (StreamWriter writer = new StreamWriter(_proveFile))
            {
                int passed = 0;
                foreach (Experiment experiment in _experiments)
                {
                    if (experiment.passed) passed++;
                    writer.WriteLine((experiment.passed ? "PASS  " : "FAIL  ") + experiment.name + "  [" + experiment.measured + "]");
                }
                writer.WriteLine();
                writer.WriteLine(passed + " of " + _experiments.Count + " experiments passed");
                writer.WriteLine();

                int shotsPassed = 0;
                foreach (ShotTest test in _shotTests)
                {
                    if (test.passed) shotsPassed++;
                    writer.WriteLine((test.passed ? "PASS  " : "FAIL  ") + test.shot.family + " / " + test.shot.name + "  [" + test.measured + "]");
                }
                writer.WriteLine();
                writer.WriteLine(shotsPassed + " of " + _shotTests.Count + " library shots passed");
            }
        }

        private IEnumerator ScreenshotAndQuit(float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (_screenshotFile != null)
            {
                ScreenCapture.CaptureScreenshot(_screenshotFile);
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Application.Quit();
        }

        // ------------------------------------------------------------------ shots

        /// <summary>Resets the ball and plays the shot currently set up.</summary>
        public void Fire()
        {
            _trail.Clear();
            _log.Clear();
            _shot = new ShotRecord();
            _shotTime = 0f;
            _shotFinished = false;
            _pendingLaunchCapture = false;
            _verdict = "in flight";
            _actualLine.positionCount = 0;
            _predictedLine.positionCount = 0;
            _ghostLine.positionCount = 0;

            TableTennisTuning tuning = settings.Current;
            float radius = settings.ballRadius;
            Vector3 start = new Vector3(0f, TableHeight + Mathf.Max(startHeight, radius + 0.005f), -TableLength * 0.5f - 0.2f);
            Vector3 spin = TableTennisBall.MakeSpin(Vector3.forward, topspinRpm, sidespinRpm);
            Vector3 target = new Vector3(targetX, TableHeight, targetZ);

            bool usesTarget = mode == Mode.PlacedShot || mode == Mode.BatSwing;
            _targetMarker.gameObject.SetActive(usesTarget);
            _targetMarker.position = target + Vector3.up * 0.001f;
            _bat.gameObject.SetActive(mode == Mode.BatSwing);

            if (mode == Mode.Rally)
            {
                EnterRally();
                _rally.Begin();
                return;
            }
            _activeShotTest = -1;
            _comboRunning = false;
            if (_rally.Running) _rally.Stop();

            switch (mode)
            {
                case Mode.PlacedShot:
                    _ball.Launch(start, Vector3.zero, Vector3.zero);
                    _ball.HitToward(target, flightTime, topspinRpm, sidespinRpm);
                    break;

                case Mode.RawLaunch:
                    float elevation = elevationDeg * Mathf.Deg2Rad;
                    _ball.Launch(start, new Vector3(0f, Mathf.Sin(elevation), Mathf.Cos(elevation)) * speed, spin);
                    break;

                case Mode.DropTest:
                    _ball.Launch(new Vector3(0f, TableHeight + radius + dropHeight, TableLength * 0.25f), Vector3.zero, spin);
                    break;

                case Mode.BatSwing:
                    // The ball is dropped and the bat swings through the point it will have fallen to.
                    _ball.Launch(start, Vector3.zero, Vector3.zero);
                    Quaternion rotation = Quaternion.AngleAxis(batTiltDeg, Vector3.right);
                    Vector3 faceNormal = rotation * Vector3.forward;
                    _batVelocity = Vector3.forward * batSpeed + Vector3.up * batBrush + Vector3.right * batSide;
                    float ballTime = SwingHitTime * tuning.simulationSpeed;
                    Vector3 ballAtHit = start + Physics.gravity * (0.5f * tuning.gravityScale * ballTime * ballTime);
                    // The hand carries the grip along the swing while the wrist turns the bat about it,
                    // timed so the blade is at the chosen angle when it reaches the ball.
                    Vector3 bladeAtHit = ballAtHit - faceNormal * (radius + 0.006f);
                    _batGrip = bladeAtHit - rotation * Vector3.up * GripToBlade - _batVelocity * SwingHitTime;
                    _batAngle = batTiltDeg - batWristSnap * SwingHitTime;
                    PoseBat();
                    _batSurface.ResetMotion();
                    Physics.SyncTransforms();
                    break;
            }

            if (mode != Mode.BatSwing && mode != Mode.DropTest) CaptureLaunch();
        }

        /// <summary>Common setup for anything played by the two computer players.</summary>
        private void EnterRally()
        {
            mode = Mode.Rally;
            _trail.Clear();
            _log.Clear();
            _shotFinished = false;
            _pendingLaunchCapture = false;
            _predictedLine.positionCount = 0;
            _ghostLine.positionCount = 0;
            _bat.gameObject.SetActive(false);
            _targetMarker.gameObject.SetActive(false);
            _rallyPathVersion = -1;
            _rallyPeakSpeed = 0f;
            _activeShotTest = -1;
            _comboRunning = false;
            _comboLog.Clear();
        }

        // ------------------------------------------------------------------ shot library

        private void BuildShotTests()
        {
            foreach (TableTennisShot shot in TableTennisShotLibrary.All)
                _shotTests.Add(new ShotTest { shot = shot });
            _rally.ShotLanded += OnRallyShotLanded;
            _rally.SequenceFinished += OnRallySequenceFinished;
        }

        /// <summary>Plays one library shot on its own: a suitable feed from player 2, then the shot from player 1.</summary>
        private void StartShotTest(int index)
        {
            _tour = false;
            _activeExperiment = -1;
            EnterRally();
            ShotTest test = _shotTests[index];
            test.done = false;
            test.measured = "";
            _activeShotTest = index;
            _testedOutcome = null;
            _familyOpen[(int)test.shot.family] = true;

            List<TableTennisShot> sequence = new List<TableTennisShot>();
            if (!test.shot.isServe) sequence.Add(TableTennisShotLibrary.Feed(test.shot.feed));
            sequence.Add(test.shot);
            _rally.seed = 1;
            _rally.PlaySequence(sequence, test.shot.isServe ? 0 : 1, false);
        }

        private void TestShots(bool onlySelected)
        {
            _shotQueue.Clear();
            for (int i = 0; i < _shotTests.Count; i++)
            {
                if (onlySelected && !_shotTests[i].selected) continue;
                _shotTests[i].done = false;
                _shotTests[i].measured = "";
                _shotQueue.Enqueue(i);
            }
            if (_shotQueue.Count > 0) StartShotTest(_shotQueue.Dequeue());
        }

        /// <summary>Plays the given shots as one exchange between the two players, over and over.</summary>
        private void PlayCombination(List<TableTennisShot> shots)
        {
            if (shots.Count == 0) return;
            _tour = false;
            _activeExperiment = -1;
            _shotQueue.Clear();
            EnterRally();
            _comboRunning = true;
            _rally.seed = 1;
            _rally.PlaySequence(shots, 0, true);
        }

        private void PlayCombination(params string[] names)
        {
            List<TableTennisShot> shots = new List<TableTennisShot>();
            foreach (ShotTest test in _shotTests) test.selected = false;
            foreach (string name in names)
            {
                TableTennisShot shot = TableTennisShotLibrary.Find(name);
                if (shot == null) continue;
                shots.Add(shot);
                foreach (ShotTest test in _shotTests)
                    if (test.shot == shot) test.selected = true;
            }
            PlayCombination(shots);
        }

        private List<TableTennisShot> SelectedShots(bool includeServes)
        {
            List<TableTennisShot> shots = new List<TableTennisShot>();
            foreach (ShotTest test in _shotTests)
                if (test.selected && (includeServes || !test.shot.isServe)) shots.Add(test.shot);
            return shots;
        }

        private void OnRallyShotLanded(ShotOutcome outcome)
        {
            if (outcome.speed > _rallyPeakSpeed) _rallyPeakSpeed = outcome.speed;
            if (_activeShotTest >= 0 && outcome.shot == _shotTests[_activeShotTest].shot) _testedOutcome = outcome;
            if (_comboRunning)
            {
                if (_comboLog.Count >= 10) _comboLog.RemoveAt(0);
                _comboLog.Add("Player " + outcome.hitter + ", " + outcome.shot.name + ":  " + Describe(outcome));
            }
        }

        private void OnRallySequenceFinished()
        {
            if (_activeShotTest < 0) return;
            ShotTest test = _shotTests[_activeShotTest];
            test.passed = Judge(test.shot, _testedOutcome, out test.measured);
            test.done = true;

            if (_shotQueue.Count > 0)
            {
                StartShotTest(_shotQueue.Dequeue());
            }
            else if (_proveShots)
            {
                _proveShots = false;
                WriteResults();
                StartCoroutine(ScreenshotAndQuit(0.3f));
            }
            else if (autoRepeat)
            {
                int again = _activeShotTest;
                bool passed = test.passed;
                string measured = test.measured;
                StartShotTest(again);       // keep showing this shot
                test.done = true; test.passed = passed; test.measured = measured;
            }
        }

        private static string Describe(ShotOutcome o)
        {
            if (o.fault != null) return "FAULT, " + o.fault;
            string spin = Mathf.Abs(o.topspinRpm) < 200f ? "no top/backspin"
                : (o.topspinRpm > 0f ? "topspin " : "backspin ") + Mathf.Abs(o.topspinRpm).ToString("0") + " rpm";
            if (Mathf.Abs(o.sidespinRpm) >= 200f) spin += ", sidespin " + Mathf.Abs(o.sidespinRpm).ToString("0") + " rpm";
            return "landed " + (Flat(o.landing - o.target) * 100f).ToString("0.0") + " cm from target at " +
                   o.speed.ToString("0.0") + " m/s, " + spin;
        }

        /// <summary>
        /// The automatic check applied to every shot: it must land on the far side at its
        /// target, be playable as specified, and its spin must bend the flight the right way
        /// compared with the same launch without spin.
        /// </summary>
        private static bool Judge(TableTennisShot shot, ShotOutcome o, out string measured)
        {
            if (o == null) { measured = "the shot was never played"; return false; }
            if (o.fault != null) { measured = "fault: " + o.fault; return false; }

            float miss = Flat(o.landing - o.target);
            bool ok = o.landed && miss < (shot.isServe ? 0.12f : 0.06f) && !o.spinChanged;
            measured = Describe(o);

            if (shot.isServe)
            {
                ok &= o.ownSideBounce;
                measured += o.ownSideBounce ? "; bounced on the server's side first" : "; did NOT bounce on the server's side";
            }
            if (o.spinChanged) measured += "; could not be played as specified";

            if (o.hasGhost)
            {
                Vector3 travel = o.target - o.from;
                travel.y = 0f;
                travel.Normalize();
                Vector3 difference = o.landing - o.ghostLanding;
                float along = Vector3.Dot(difference, travel) * 100f;
                float across = Vector3.Dot(difference, Vector3.Cross(Vector3.up, travel)) * 100f;
                bool highArc = shot.flightTime >= 0.95f;
                if (highArc && Mathf.Abs(o.topspinRpm) >= 1000f)
                {
                    // On a high ball, spin acts sideways to a steep path: topspin pushes the ball
                    // forward while it climbs. So there is no "dips shorter" rule to check here.
                    measured += "; high arc, lands " + Mathf.Abs(along).ToString("0") + " cm " +
                                (along > 0f ? "further" : "shorter") + " than with no spin";
                }
                else if (o.topspinRpm >= 1000f)
                {
                    ok &= along < -1f;
                    measured += "; dips " + (-along).ToString("0") + " cm shorter than with no spin";
                }
                else if (o.topspinRpm <= -1000f)
                {
                    ok &= along > 1f;
                    measured += "; floats " + along.ToString("0") + " cm further than with no spin";
                }
                if (Mathf.Abs(o.sidespinRpm) >= 1000f)
                {
                    ok &= across * o.sidespinRpm > 0f && Mathf.Abs(across) > 2f;
                    measured += "; curves " + Mathf.Abs(across).ToString("0") + " cm to the " + (across > 0f ? "right" : "left");
                }
            }
            if (o.slowed && !shot.isServe) measured += " (given " + o.flightTime.ToString("0.00") + " s of flight to clear the net)";
            return ok;
        }

        private void DrawShotLibrary()
        {
            GUILayout.Label("Shot library  (" + _shotTests.Count + " shots)", _heading);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Test all")) TestShots(false);
            if (GUILayout.Button("Test selected")) TestShots(true);
            if (GUILayout.Button("Select none")) foreach (ShotTest test in _shotTests) test.selected = false;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Play selected in order")) PlayCombination(SelectedShots(true));
            if (GUILayout.Button("Rally with selected"))
            {
                List<TableTennisShot> pool = SelectedShots(false);
                _rally.shotPool.Clear();
                _rally.shotPool.AddRange(pool); // empty = the whole library
                _tour = false;
                _activeExperiment = -1;
                _shotQueue.Clear();
                mode = Mode.Rally;
                Fire();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Ready-made combinations:");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("3rd-ball attack"))
                PlayCombination("Backspin serve (short)", "Backhand push (long)", "Forehand loop (slow, heavy spin)", "Block", "Loop kill");
            if (GUILayout.Button("Loop v chop"))
                PlayCombination("Topspin serve (long, fast)", "Forehand chop", "Forehand loop (slow, heavy spin)", "Backhand chop", "Loop drive (power loop)");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Lob and smash"))
                PlayCombination("Topspin serve (long, fast)", "Lob", "Smash", "Fishing", "Smash", "Topspin lob", "Smash");
            if (GUILayout.Button("Short game"))
                PlayCombination("Backspin serve (short)", "Forehand push (short)", "Drop shot", "Forehand flick", "Block");
            GUILayout.EndHorizontal();

            Color normal = GUI.contentColor;
            foreach (ShotFamily family in Enum.GetValues(typeof(ShotFamily)))
            {
                int total = 0, passed = 0, done = 0;
                foreach (ShotTest test in _shotTests)
                {
                    if (test.shot.family != family) continue;
                    total++;
                    if (test.done) done++;
                    if (test.done && test.passed) passed++;
                }
                bool open = _familyOpen[(int)family];
                string title = (open ? "-  " : "+  ") + family + " shots  (" + total + ")" +
                               (done > 0 ? "     " + passed + " of " + done + " tested passed" : "");
                if (GUILayout.Button(title, _foldout)) _familyOpen[(int)family] = !open;
                if (!open) continue;

                for (int i = 0; i < _shotTests.Count; i++)
                {
                    ShotTest test = _shotTests[i];
                    if (test.shot.family != family) continue;
                    bool active = i == _activeShotTest;
                    string status = active && !test.done ? "RUNNING" : !test.done ? "-" : test.passed ? "PASS" : "FAIL";

                    GUILayout.BeginHorizontal();
                    GUI.contentColor = !test.done ? new Color(0.75f, 0.75f, 0.75f)
                        : test.passed ? new Color(0.45f, 0.9f, 0.5f) : new Color(1f, 0.45f, 0.4f);
                    GUILayout.Label(status, GUILayout.Width(62f));
                    GUI.contentColor = normal;
                    test.selected = GUILayout.Toggle(test.selected, "", GUILayout.Width(18f));
                    if (GUILayout.Button((active ? "> " : "") + test.shot.name))
                    {
                        _shotQueue.Clear();
                        StartShotTest(i);
                    }
                    GUILayout.EndHorizontal();

                    if (active) GUILayout.Label(test.shot.description, _wrap);
                    if (test.measured.Length > 0) GUILayout.Label("    " + test.measured, _wrap);
                }
            }
        }

        private void PoseBat()
        {
            Quaternion rotation = Quaternion.AngleAxis(_batAngle, Vector3.right);
            _bat.rotation = rotation;
            _bat.position = _batGrip + rotation * Vector3.up * GripToBlade;
        }

        /// <summary>Records the launch state and draws the predicted and no-spin paths from it.</summary>
        private void CaptureLaunch()
        {
            BallState state = _ball.State;
            _shot.launchSpeed = state.velocity.magnitude;
            _shot.launchTopspin = _ball.TopspinRpm;
            _shot.launchSidespin = _ball.SidespinRpm;

            _ball.Predict(state, _scratch, 1.6f);
            _shot.predictedLanding = FirstLanding(_scratch);
            SetLine(_predictedLine, _scratch);

            state.spin = Vector3.zero;
            _ball.Predict(state, _scratch, 1.6f);
            _shot.ghostLanding = FirstLanding(_scratch);
            _shot.hasGhost = true;
            SetLine(_ghostLine, _scratch);
        }

        /// <summary>First point of a predicted path where the ball turns from falling to rising: its first bounce.</summary>
        private static Vector3 FirstLanding(List<Vector3> path)
        {
            for (int i = 1; i < path.Count - 1; i++)
                if (path[i].y < path[i - 1].y && path[i + 1].y > path[i].y) return path[i];
            return path[path.Count - 1];
        }

        private void FixedUpdate()
        {
            if (_ball == null) return;

            // Trail points are taken here, in physics order, so bounce points slot in correctly.
            // The orange trail is only the last TrailSeconds of flight, fading out behind the ball.
            _trail.Add(_ball.State.position);
            int keep = Mathf.Max(2, Mathf.RoundToInt(TrailSeconds / Time.fixedDeltaTime));
            while (_trail.Count > keep) _trail.RemoveAt(0);
            _trailDirty = true;

            if (mode == Mode.Rally)
            {
                // Let an experiment end after its shot count.
                if (_rallyTestShots > 0 && !_proveDone && _proveFile != null &&
                    (_rally.Shots >= _rallyTestShots || _rally.Faults > 0))
                {
                    _proveDone = true;
                    File.WriteAllText(_proveFile, "style " + settings.style.ToString("0.0", CultureInfo.InvariantCulture) + ": " +
                        _rally.LongestRally + " shots in a row, " + _rally.Faults + " faults" +
                        (_rally.Faults > 0 ? " (" + _rally.LastFault + ")" : "") + "; pace " +
                        _rally.pace.ToString("0.00", CultureInfo.InvariantCulture) + " -> " +
                        _rally.CurrentPace.ToString("0.00", CultureInfo.InvariantCulture) + ", fastest ball " +
                        _rallyPeakSpeed.ToString("0.0", CultureInfo.InvariantCulture) + " m/s, at limit: " + _rally.AtLimit + "\n");
                    StartCoroutine(ScreenshotAndQuit(0.2f));
                }
                if (_activeExperiment >= 0 && !_shotFinished && _rally.Running &&
                    (_rally.Shots >= _rallyShotGoal || _rally.Faults > 0))
                {
                    _shot.rallyShots = _rally.LongestRally;
                    _shot.rallyFaults = _rally.Faults;
                    _shot.rallyFirstSpeed = _rally.FirstShotSpeed;
                    _shot.rallyLastSpeed = _rallyPeakSpeed;
                    _shot.rallyFirstTime = _rally.pace;
                    _shot.rallyLastTime = _rally.CurrentPace;
                    _shotFinished = true;
                    _pauseUntil = Time.unscaledTime + (_proveFile != null ? 0f : 0.7f);
                }
                return;
            }

            if (_shotFinished) return;
            _shotTime += Time.fixedDeltaTime;

            // Runs before the ball's own step, so this is the state left by the previous step.
            if (_pendingLaunchCapture)
            {
                _pendingLaunchCapture = false;
                CaptureLaunch();
            }
            _velocityBeforeStep = _ball.Velocity;

            if (_shot.landed)
                _shot.reboundApex = Mathf.Max(_shot.reboundApex, _ball.State.position.y - TableHeight - settings.ballRadius);

            if (mode == Mode.BatSwing && _shotTime <= SwingDuration)
            {
                _batGrip += _batVelocity * Time.fixedDeltaTime;
                _batAngle += batWristSnap * Time.fixedDeltaTime;
                PoseBat();
            }

            bool finished = _shotTime > 4.5f || (_shot.landed && _shotTime - _landedTime > (mode == Mode.DropTest ? 0.6f : 0.9f));
            if (finished)
            {
                _shotFinished = true;
                _pauseUntil = Time.unscaledTime + (_proveFile != null ? 0f : 0.7f);
            }
        }

        private void Update()
        {
            if (_ball == null) return;
            Time.timeScale = _proveFile != null ? 8f : playbackSpeed;

            if (_shotFinished && Time.unscaledTime >= _pauseUntil)
            {
                _shotFinished = false;
                OnShotFinished();
            }

            if (mode == Mode.Rally && _rally.PathVersion != _rallyPathVersion)
            {
                _rallyPathVersion = _rally.PathVersion;
                SetLine(_predictedLine, _rally.PredictedPath);
            }

            ApplyCamera();

            if (_trailDirty)
            {
                _trailDirty = false;
                SetLine(_actualLine, _trail);
            }
        }

        private void OnBounced(BounceInfo info)
        {
            if (info.impactSpeed < 0.3f) return; // ignore rolling contact

            _trail.Add(info.point + info.normal * settings.ballRadius);
            if (mode == Mode.Rally) return; // the rally keeps its own score
            if (_log.Count < 12)
            {
                _log.Add(_shotTime.ToString("0.00") + "s  " + (info.kind == TableTennisSurface.Kind.Racket ? "Bat" : info.kind.ToString()) +
                         ":  hit at " + info.impactSpeed.ToString("0.0") + " m/s, left at " + _ball.Velocity.magnitude.ToString("0.0") +
                         " m/s with " + _ball.TopspinRpm.ToString("0") + " rpm");
            }

            if (info.kind == TableTennisSurface.Kind.Racket)
            {
                if (!_shot.hitByBat)
                {
                    _shot.hitByBat = true;
                    _pendingLaunchCapture = true; // measured on the next step, outside this callback
                }
                return;
            }

            if (_shot.landed) return;
            if (mode == Mode.BatSwing && !_shot.hitByBat) return;
            bool isTable = info.kind == TableTennisSurface.Kind.Table;
            if (!isTable && info.kind != TableTennisSurface.Kind.Floor) return;

            _shot.landed = true;
            _shot.landingKind = info.kind;
            _shot.landing = info.point;
            _shot.speedBeforeLanding = _velocityBeforeStep.magnitude;
            _shot.forwardBeforeLanding = _velocityBeforeStep.z;
            _shot.forwardAfterLanding = _ball.Velocity.z;
            _landedTime = _shotTime;

            if (mode == Mode.DropTest) _verdict = "bounced";
            else if (!isTable) _verdict = "OUT - missed the table";
            else if (info.point.z < 0f) _verdict = "FAULT - bounced on own side";
            else _verdict = "IN";

            if (_targetMarker.gameObject.activeSelf)
            {
                _shot.missFromTarget = Flat(info.point - _targetMarker.position);
                _verdict += "   (" + (_shot.missFromTarget * 100f).ToString("0.0") + " cm from target)";
            }
        }

        // ------------------------------------------------------------------ UI

        private void OnGUI()
        {
            if (_ball == null) return;
            if (_wrap == null)
            {
                _wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
                _heading = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 14 };
                _foldout = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft };
                _panelBackground = new Texture2D(1, 1);
                _panelBackground.SetPixel(0, 0, new Color(0.16f, 0.17f, 0.2f));
                _panelBackground.Apply();
            }

            // Scale the panel with the window, whatever shape the window manager gives it.
            float ui = Mathf.Clamp(Mathf.Min(Screen.height / 1000f, Screen.width / 1500f), 0.7f, 3f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
            float screenHeight = Screen.height / ui;
            _camera.rect = new Rect(PanelWidth * ui / Screen.width, 0f, 1f - PanelWidth * ui / Screen.width, 1f);

            // The camera does not draw behind the panel, so paint a solid background there every frame.
            GUI.DrawTexture(new Rect(0f, 0f, PanelWidth, screenHeight), _panelBackground);
            GUILayout.BeginArea(new Rect(8f, 6f, PanelWidth - 16f, screenHeight - 12f));
            _panelScroll = GUILayout.BeginScrollView(_panelScroll);

            DrawQuickStart();
            GUILayout.Space(10f);
            DrawResult();
            GUILayout.Space(10f);
            DrawShotLibrary();
            GUILayout.Space(10f);
            DrawExperiments();
            GUILayout.Space(10f);
            DrawView();
            GUILayout.Space(10f);
            DrawManualShot();
            GUILayout.Space(10f);
            GUILayout.Label("Physics settings", _heading);
            _tuningPanel.DrawContents();
            ApplyPhysicsRate();

            GUILayout.EndScrollView();
            GUILayout.EndArea();

            HandleViewInput(Event.current);
        }

        /// <summary>Switches straight to random match play from whatever the bench was doing.</summary>
        public void StartRandomMatch()
        {
            _tour = false;
            _activeExperiment = -1;
            _shotQueue.Clear();
            EnterRally();
            _rally.BeginRandomMatch();
        }

        private void DrawQuickStart()
        {
            bool inMatch = mode == Mode.Rally && _rally.Running && !_rally.InSequence && _rally.playToWin;
            Color normal = GUI.backgroundColor;
            if (inMatch) GUI.backgroundColor = new Color(0.45f, 0.9f, 0.5f);
            if (GUILayout.Button(inMatch ? "RANDOM MATCH PLAY  (running - click for a new match)" : "RANDOM MATCH PLAY",
                    GUILayout.Height(40f)))
                StartRandomMatch();
            GUI.backgroundColor = normal;
            GUILayout.Label("Both players pick random shots and go for winners. Shortcut: press M.", _wrap);

            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.M)
            {
                StartRandomMatch();
                e.Use();
            }
        }

        private void DrawExperiments()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Experiments", _heading);
            if (GUILayout.Button("Run all", GUILayout.Width(90f))) RunAllExperiments();
            GUILayout.EndHorizontal();

            Color normal = GUI.contentColor;
            for (int i = 0; i < _experiments.Count; i++)
            {
                Experiment experiment = _experiments[i];
                bool active = i == _activeExperiment;
                string status = active && !experiment.done ? "RUNNING" : !experiment.done ? "-" : experiment.passed ? "PASS" : "FAIL";

                GUILayout.BeginHorizontal();
                GUI.contentColor = !experiment.done ? new Color(0.75f, 0.75f, 0.75f)
                    : experiment.passed ? new Color(0.45f, 0.9f, 0.5f) : new Color(1f, 0.45f, 0.4f);
                GUILayout.Label(status, GUILayout.Width(70f));
                GUI.contentColor = normal;
                if (GUILayout.Button((active ? "> " : "") + experiment.name))
                {
                    _tour = false;
                    experiment.done = false;
                    experiment.measured = "";
                    StartExperiment(i);
                }
                GUILayout.EndHorizontal();

                if (active) GUILayout.Label(experiment.claim, _wrap);
                if (experiment.measured.Length > 0) GUILayout.Label("    " + experiment.measured, _wrap);
            }
        }

        private void DrawResult()
        {
            if (mode == Mode.Rally)
            {
                ShotOutcome last = _rally.LastShot;
                GUILayout.Label(_comboRunning ? "This combination" : _activeShotTest >= 0 ? "This shot test" : "This rally", _heading);
                if (last != null)
                {
                    GUILayout.Label("Player " + last.hitter + " played:  " + last.shot.name, _wrap);
                    GUILayout.Label(last.speed.ToString("0.0") + " m/s off the bat,  " +
                                    (last.topspinRpm >= 0f ? "topspin " : "backspin ") + Mathf.Abs(last.topspinRpm).ToString("0") +
                                    " rpm,  sidespin " + last.sidespinRpm.ToString("0") + " rpm");
                }
                if (last != null && last.intent.Length > 0) GUILayout.Label("Going for the winner: " + last.intent, _wrap);
                if (_comboRunning)
                {
                    for (int i = 0; i < _comboLog.Count; i++) GUILayout.Label(_comboLog[i], _wrap);
                }
                else if (_activeShotTest < 0)
                {
                    GUILayout.Label("Shots in a row:  " + _rally.Shots + "     longest: " + _rally.LongestRally + "     faults: " + _rally.Faults);
                    GUILayout.Label("Pace:  " + _rally.CurrentPace.ToString("0.00") + "x of each shot's normal flight time");
                    if (_rally.AtLimit)
                        GUILayout.Label("At the limit: any faster and the ball could not clear the net and still land on the table.", _wrap);
                    if (_rally.LastFault.Length > 0) GUILayout.Label("Last fault: " + _rally.LastFault, _wrap);
                }
                GUILayout.Label("Orange trail = where the ball just came from.  White = predicted flight of the current shot.", _wrap);
                return;
            }

            GUILayout.Label("This shot", _heading);
            GUILayout.Label("Result:  " + _verdict, _wrap);
            GUILayout.Label("Ball:  " + _ball.Velocity.magnitude.ToString("0.0") + " m/s,  topspin " +
                            _ball.TopspinRpm.ToString("0") + " rpm,  sidespin " + _ball.SidespinRpm.ToString("0") + " rpm");
            for (int i = 0; i < _log.Count; i++) GUILayout.Label(_log[i], _wrap);
            GUILayout.Label("Orange trail = where the ball just came from.  White = predicted.  Grey = same shot with no spin.", _wrap);
        }

        private void DrawView()
        {
            GUILayout.Label("View", _heading);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Angled")) SetView(0);
            if (GUILayout.Button("Side")) SetView(1);
            if (GUILayout.Button("Top")) SetView(2);
            if (GUILayout.Button("Behind")) SetView(3);
            if (GUILayout.Button("Player")) SetView(4);
            GUILayout.EndHorizontal();
            GUILayout.Label("Drag in the view to orbit, right-drag to pan, scroll to zoom.", _wrap);
            Slider("Playback speed", ref playbackSpeed, 0.05f, 1f, "0.00", "x");
            autoRepeat = GUILayout.Toggle(autoRepeat, " Keep repeating");
        }

        private void DrawManualShot()
        {
            GUILayout.Label("Manual shot", _heading);
            bool changed = false;

            Mode chosen = (Mode)GUILayout.SelectionGrid((int)mode, ModeNames, 2);
            if (chosen != mode)
            {
                mode = chosen;
                _rallyShotGoal = int.MaxValue;
                changed = true;
            }

            if (mode == Mode.Rally)
            {
                if (Slider("Pace (1 = normal, lower = faster)", ref _rally.pace, 0.4f, 1.5f, "0.00", "x")) _rally.ResetPace();
                _rally.playToWin = GUILayout.Toggle(_rally.playToWin, " Play to win (random shots, aimed away from the opponent)");
                _rally.superhuman = GUILayout.Toggle(_rally.superhuman, " Superhuman players (reach everything)");
                _rally.speedUp = GUILayout.Toggle(_rally.speedUp, " Get faster and faster");
                Slider("Faster by, each shot", ref _rally.speedUpPercent, 0f, 10f, "0.0", " %");
                Slider("Spin (1 = as in the shot library)", ref _rally.spinScale, 0f, 1.5f, "0.00", "x");
                Slider("Placement variety", ref _rally.placementVariety, 0f, 1f, "0.00", "");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Back to starting pace", GUILayout.Height(28f))) _rally.ResetPace();
                if (GUILayout.Button("Restart rally", GUILayout.Height(28f)))
                {
                    _rally.seed++;
                    changed = true;
                }
                GUILayout.EndHorizontal();
                if (changed)
                {
                    _tour = false;
                    _activeExperiment = -1;
                    Fire();
                }
                return;
            }

            if (mode != Mode.BatSwing)
            {
                changed |= Slider("Topspin (negative = backspin)", ref topspinRpm, -9000f, 9000f, "0", " rpm");
                changed |= Slider("Sidespin (positive curves right)", ref sidespinRpm, -6000f, 6000f, "0", " rpm");
            }

            switch (mode)
            {
                case Mode.PlacedShot:
                    changed |= Slider("Flight time", ref flightTime, 0.3f, 1.2f, "0.00", " s");
                    changed |= Slider("Target across table", ref targetX, -0.7f, 0.7f, "0.00", " m");
                    changed |= Slider("Target depth past net", ref targetZ, 0.15f, 1.3f, "0.00", " m");
                    changed |= Slider("Start height above table", ref startHeight, 0.05f, 0.6f, "0.00", " m");
                    break;
                case Mode.RawLaunch:
                    changed |= Slider("Launch speed", ref speed, 2f, 30f, "0.0", " m/s");
                    changed |= Slider("Launch angle", ref elevationDeg, -20f, 45f, "0", " deg");
                    changed |= Slider("Start height above table", ref startHeight, 0.05f, 0.6f, "0.00", " m");
                    break;
                case Mode.DropTest:
                    changed |= Slider("Drop height", ref dropHeight, 0.1f, 1f, "0.00", " m");
                    break;
                case Mode.BatSwing:
                    changed |= Slider("Swing forward", ref batSpeed, 0f, 15f, "0.0", " m/s");
                    changed |= Slider("Brush up (+) or chop down (-)", ref batBrush, -8f, 8f, "0.0", " m/s");
                    changed |= Slider("Swing across (+ right, - left)", ref batSide, -8f, 8f, "0.0", " m/s");
                    changed |= Slider("Bat angle (closed +, open -)", ref batTiltDeg, -45f, 60f, "0", " deg");
                    changed |= Slider("Wrist snap", ref batWristSnap, 0f, 1500f, "0", " deg/s");
                    changed |= Slider("Contact height above table", ref startHeight, 0.05f, 0.6f, "0.00", " m");
                    changed |= Slider("Aim target across table", ref targetX, -0.7f, 0.7f, "0.00", " m");
                    changed |= Slider("Aim target depth past net", ref targetZ, 0.15f, 1.3f, "0.00", " m");
                    break;
            }

            if (GUILayout.Button("Fire", GUILayout.Height(28f))) changed = true;
            if (changed)
            {
                // Any manual change leaves the guided experiments and plays this shot instead.
                _tour = false;
                _activeExperiment = -1;
                Fire();
            }
        }

        private static bool Slider(string label, ref float value, float min, float max, string format, string unit)
        {
            GUILayout.Label(label + ":  " + value.ToString(format, CultureInfo.InvariantCulture) + unit);
            float changed = GUILayout.HorizontalSlider(value, min, max);
            if (Mathf.Approximately(changed, value)) return false;
            value = changed;
            return true;
        }

        /// <summary>Physics steps at the headset rate while the VR preset is on, otherwise at 100 Hz.</summary>
        private void ApplyPhysicsRate()
        {
            if (settings.vrProfile)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Headset refresh: " + settings.vrRefreshRate + " Hz", GUILayout.Width(170f));
                foreach (int rate in new[] { 80, 90, 120, 144 })
                    if (GUILayout.Button(rate.ToString())) settings.vrRefreshRate = rate;
                GUILayout.EndHorizontal();
            }
            float step = settings.vrProfile ? 1f / settings.vrRefreshRate : 0.01f;
            if (!Mathf.Approximately(Time.fixedDeltaTime, step))
            {
                if (settings.vrProfile) settings.ApplyVrTiming();
                else Time.fixedDeltaTime = step;
            }
        }

        // ------------------------------------------------------------------ camera

        private void SetView(int view)
        {
            _pivot = new Vector3(0f, 0.85f, 0f);
            switch (view)
            {
                case 1: _yaw = -90f; _pitch = 4f; _distance = 4.6f; break;    // side on, ball travels left to right
                case 2: _yaw = -90f; _pitch = 89f; _distance = 4.6f; break;   // top down
                case 3: _yaw = 0f; _pitch = 18f; _distance = 4.2f; break;     // behind the hitter
                case 4:                                                        // player's eye level, as in a headset
                    _pivot = new Vector3(0f, 1.0f, 0f); _yaw = 0f; _pitch = 14f; _distance = 2.45f; break;
                default: _yaw = -55f; _pitch = 22f; _distance = 4.4f; break;  // angled
            }
            ApplyCamera();
        }

        private void ApplyCamera()
        {
            if (_camera == null) return;
            Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            _camera.transform.rotation = rotation;
            // Stand further back in a narrow window so the whole table stays in view.
            float fit = Mathf.Max(1f, 1.5f / Mathf.Max(_camera.aspect, 0.2f));
            _camera.transform.position = _pivot - rotation * Vector3.forward * (_distance * fit);
        }

        private void HandleViewInput(Event e)
        {
            bool inView = e.mousePosition.x > PanelWidth;
            if (e.type == EventType.MouseDown) _dragInView = inView;
            else if (e.type == EventType.MouseUp) _dragInView = false;
            else if (e.type == EventType.MouseDrag && _dragInView)
            {
                if (e.button == 0)
                {
                    _yaw += e.delta.x * 0.3f;
                    _pitch = Mathf.Clamp(_pitch + e.delta.y * 0.3f, -5f, 89f);
                }
                else
                {
                    Transform cam = _camera.transform;
                    float scale = _distance * 0.0015f;
                    _pivot += (-cam.right * e.delta.x + cam.up * e.delta.y) * scale;
                }
                ApplyCamera();
                e.Use();
            }
            else if (e.type == EventType.ScrollWheel && inView)
            {
                _distance = Mathf.Clamp(_distance * (1f + e.delta.y * 0.05f), 0.5f, 14f);
                ApplyCamera();
                e.Use();
            }
        }

        // ------------------------------------------------------------------ scene helpers

        private void MakeBox(string name, Vector3 position, Vector3 size, Color color,
            TableTennisSurface.Kind kind, bool solid)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.position = position;
            box.transform.localScale = size;
            Paint(box, color);
            if (solid) box.AddComponent<TableTennisSurface>().kind = kind;
            else RemoveCollider(box);
        }

        private void Paint(GameObject target, Color color)
        {
            Renderer renderer = target.GetComponent<Renderer>();
            if (_surfaceMaterial != null) renderer.material = new Material(_surfaceMaterial);
            renderer.material.color = color;
        }

        private static void RemoveCollider(GameObject target)
        {
            Collider collider = target.GetComponent<Collider>();
            if (collider == null) return;
            collider.enabled = false;
            Destroy(collider);
        }

        private LineRenderer MakeLine(string name, Color color, float width)
        {
            LineRenderer line = new GameObject(name).AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.startWidth = width;
            line.endWidth = width;
            line.positionCount = 0;
            if (_lineMaterial != null)
            {
                line.material = new Material(_lineMaterial);
            }
            else
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null) line.material = new Material(shader);
            }
            line.startColor = color;
            line.endColor = color;
            return line;
        }

        private static void SetLine(LineRenderer line, List<Vector3> points)
        {
            line.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++) line.SetPosition(i, points[i]);
        }
    }
}
