using System;
using System.Collections.Generic;
using UnityEngine;

namespace TableTennisPhysics.Demo
{
    /// <summary>What happened to one shot, reported when it lands (or fails to).</summary>
    public class ShotOutcome
    {
        public TableTennisShot shot;
        public int hitter;                 // 1 or 2
        public Vector3 from, target;
        public float speed;                // m/s off the bat
        public float topspinRpm, sidespinRpm;
        public float flightTime;           // seconds actually used
        public bool slowed;                // given more time than asked, to clear the net
        public bool spinChanged;           // could not be played as specified
        public bool hasGhost;
        public Vector3 ghostLanding;       // where the same launch lands with no spin
        public bool ownSideBounce;         // serves: bounced on the server's side first
        public bool landed;
        public Vector3 landing;
        public string fault;               // null when the shot was good
        public string intent = "";         // what the player was trying to do, in words
    }

    /// <summary>
    /// Two computer players at a human pace. Each moves across to the ball, takes the bat
    /// back, swings through the ball at the top of its bounce and follows through.
    ///
    /// Free rally: the players work through the whole shot library (every non-serve shot,
    /// in random order) to alternating sides. With "speed up" on, each shot is quicker than
    /// the last until the fastest shot that can still clear the net and land is reached.
    ///
    /// Sequence: a scripted list of shots, played once or looped, alternating players.
    /// Used to test one shot (a feed followed by the shot) or a combination.
    ///
    /// Every shot is planned with the engine's own solver and checked against a prediction.
    /// The players' bodies, arms and wrists are animation; the ball's flight and bounce are
    /// the real physics. (For a bat whose swing physically drives the ball, see the Bat
    /// swing test in the test bench.)
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public class TableTennisRally : MonoBehaviour
    {
        public TableTennisBall ball;
        [Tooltip("Bat of the player at the -Z end.")] public Transform batNear;
        [Tooltip("Bat of the player at the +Z end.")] public Transform batFar;
        [Tooltip("Optional body of the near player (origin at the feet).")] public Transform bodyNear;
        [Tooltip("Optional body of the far player.")] public Transform bodyFar;
        [Tooltip("Optional arm of the near player: upper arm, forearm and hand, each a unit cylinder or sphere.")]
        public Transform[] armNear;
        [Tooltip("Optional arm of the far player.")] public Transform[] armFar;

        [Tooltip("Free rally pace. 1 = each shot at its natural speed; lower is faster.")]
        [Range(0.4f, 1.5f)] public float pace = 1f;

        [Tooltip("Free rally: make every shot quicker than the last.")]
        public bool speedUp = false;

        [Tooltip("How much faster each shot is than the last, in percent.")]
        [Range(0f, 10f)] public float speedUpPercent = 3f;

        [Tooltip("Scales the spin of every shot. 1 = as listed in the shot library.")]
        [Range(0f, 1.5f)] public float spinScale = 1f;

        [Tooltip("0 = always down the middle, 1 = uses the whole table.")]
        [Range(0f, 1f)] public float placementVariety = 1f;

        [Tooltip("Free rally: each player picks shots at random, favouring the attacking shot that suits the ball in front of them, and aims it as far from the opponent as the table allows.")]
        public bool playToWin = true;

        [Tooltip("Players move as fast as they need to, so nothing gets past them.")]
        public bool superhuman = true;

        [Tooltip("Random seed, so a rally can be replayed exactly.")]
        public int seed = 1;

        /// <summary>Shots used in a free rally. Defaults to every non-serve shot in the library.</summary>
        public readonly List<TableTennisShot> shotPool = new List<TableTennisShot>();

        public const float TableHeight = 0.76f;
        public const float TableLength = 2.74f;
        public const float TableWidth = 1.525f;
        public const float NetHeight = 0.1525f;

        /// <summary>Raised when a shot lands or faults. Do not start a new rally from this handler.</summary>
        public event Action<ShotOutcome> ShotLanded;
        /// <summary>Raised a moment after the last shot of a non-looping sequence has landed.</summary>
        public event Action SequenceFinished;

        public int Shots { get; private set; }
        public int LongestRally { get; private set; }
        public int Faults { get; private set; }
        public float CurrentPace { get; private set; }
        public float FirstShotSpeed { get; private set; }
        public ShotOutcome LastShot { get; private set; }
        /// <summary>True once shots cannot get any faster and still clear the net.</summary>
        public bool AtLimit { get; private set; }
        public string LastFault { get; private set; }
        public bool Running { get; private set; }
        public bool InSequence { get { return _sequence != null; } }

        /// <summary>Predicted flight of the most recent shot, and a counter that changes with each shot.</summary>
        public readonly List<Vector3> PredictedPath = new List<Vector3>();
        public int PathVersion { get; private set; }

        private const float MinFlightTime = 0.24f; // about as quick as the hardest smash crosses the table
        private const float NetMargin = 0.025f;    // clearance required over the net
        private const float HumanBatReach = 5f;        // how fast a person moves the bat between strokes, m/s
        private const float HumanFootSpeed = 2.6f;     // how fast a person moves their feet, m/s
        private const float SuperhumanBatReach = 25f;
        private const float SuperhumanFootSpeed = 14f;

        private float BatReach { get { return superhuman ? SuperhumanBatReach : HumanBatReach; } }
        private float PlayerSpeed { get { return superhuman ? SuperhumanFootSpeed : HumanFootSpeed; } }
        private const float PredictionStep = 1f / 120f;

        // Stroke shape.
        private const float BackswingLength = 0.32f;
        private const float FollowLength = 0.4f;
        private const float SwingTime = 0.2f;       // forward swing, backswing position to contact
        private const float FollowTime = 0.24f;

        // Arm and bat proportions, metres.
        private const float GripToBlade = 0.13f;
        private const float UpperArm = 0.31f;
        private const float Forearm = 0.28f;
        private static readonly Vector3 ShoulderLocal = new Vector3(0.2f, 1.38f, 0f);

        // Wrist: a damped spring, slightly under-damped so it snaps through and settles.
        private const float WristStiffness = 420f;
        private const float WristDamping = 20f;
        private const float WristCock = -32f;
        private const float WristSnap = 28f;

        private class Player
        {
            public int index;
            public Transform bat, body;
            public Transform[] arm;
            public TableTennisShot stroke; // the stroke being prepared or played
            public bool preparing;         // a ball is on its way
            public Vector3 contact;        // where the blade will meet the ball
            public float timeToContact;
            public float followTimer;
            public Vector3 followFrom;
            public Vector3 blade;
            public float tilt;
            public float wrist, wristSpeed;
        }

        private readonly Player[] _players = { new Player { index = 0 }, new Player { index = 1 } };
        private readonly List<int> _shotBag = new List<int>();
        private readonly List<Vector3> _scratch = new List<Vector3>();
        private readonly List<int> _bounces = new List<int>();
        private float _nextSide = 1f;

        private System.Random _random;
        private float _pace;
        private int _receiver;                 // 0 = near player (-Z), 1 = far player (+Z)
        private bool _bouncedOnReceiverSide;
        private float _sinceHit;
        private float _serveTimer;
        private int _server;
        private bool _subscribed;

        private IList<TableTennisShot> _sequence;
        private int _sequenceIndex;
        private bool _sequenceLoop;
        private int _sequenceFirstHitter;
        private bool _lastShotPlayed;          // sequence: waiting for the final shot to land
        private float _finishTimer;

        // ------------------------------------------------------------------ control

        /// <summary>Starts a free rally using the shot pool.</summary>
        public void Begin()
        {
            _sequence = null;
            if (shotPool.Count == 0)
                foreach (TableTennisShot shot in TableTennisShotLibrary.All)
                    if (!shot.isServe) shotPool.Add(shot);
            StartPlay(0);
        }

        /// <summary>
        /// One call to start random match play: each player picks shots at random from the whole
        /// library and goes for a winner, and (by default) both are fast enough to return anything.
        /// </summary>
        public void BeginRandomMatch(bool superhumanPlayers = true)
        {
            playToWin = true;
            superhuman = superhumanPlayers;
            shotPool.Clear();
            seed++;
            Begin();
        }

        /// <summary>
        /// Plays the given shots in order, players alternating, starting with firstHitter (0 or 1).
        /// The first shot is struck from the hand: a serve if it is one, otherwise a plain feed.
        /// </summary>
        public void PlaySequence(IList<TableTennisShot> shots, int firstHitter, bool loop)
        {
            _sequence = shots;
            _sequenceLoop = loop;
            _sequenceFirstHitter = firstHitter;
            StartPlay(firstHitter);
        }

        private void StartPlay(int server)
        {
            _random = new System.Random(seed);
            Shots = 0;
            LongestRally = 0;
            Faults = 0;
            AtLimit = false;
            LastFault = "";
            LastShot = null;
            _shotBag.Clear();
            _pace = pace;
            CurrentPace = pace;
            FirstShotSpeed = 0f;
            _sequenceIndex = 0;
            _lastShotPlayed = false;
            _finishTimer = 0f;
            _serveTimer = 0f;
            Running = true;
            enabled = true;
            if (!_subscribed)
            {
                ball.Bounced += OnBounced;
                _subscribed = true;
            }

            _players[0].bat = batNear; _players[0].body = bodyNear; _players[0].arm = armNear;
            _players[1].bat = batFar; _players[1].body = bodyFar; _players[1].arm = armFar;
            SetVisible(true);
            foreach (Player player in _players)
            {
                player.preparing = false;
                player.followTimer = 0f;
                player.blade = ReadyPosition(player.index);
                player.tilt = 0f;
                player.wrist = 0f;
                player.wristSpeed = 0f;
                player.stroke = null;
                if (player.body != null)
                {
                    player.body.position = new Vector3(-Direction(player.index) * 0.25f, 0f, StanceZ(player.index, player.blade));
                    player.body.rotation = Quaternion.LookRotation(Vector3.forward * Direction(player.index));
                }
            }
            _server = server;
            Serve();
        }

        public void Stop()
        {
            Running = false;
            enabled = false;
            if (_subscribed)
            {
                ball.Bounced -= OnBounced;
                _subscribed = false;
            }
            SetVisible(false);
        }

        /// <summary>Goes back to the starting pace without stopping the rally.</summary>
        public void ResetPace()
        {
            _pace = pace;
            AtLimit = false;
        }

        private void OnDestroy()
        {
            if (_subscribed && ball != null) ball.Bounced -= OnBounced;
        }

        private void SetVisible(bool visible)
        {
            Show(batNear, visible); Show(batFar, visible);
            Show(bodyNear, visible); Show(bodyFar, visible);
            if (armNear != null) foreach (Transform part in armNear) Show(part, visible);
            if (armFar != null) foreach (Transform part in armFar) Show(part, visible);
        }

        private static void Show(Transform target, bool visible)
        {
            if (target != null) target.gameObject.SetActive(visible);
        }

        /// <summary>The next shot to be played, or null when a sequence has run out.</summary>
        private TableTennisShot NextShot()
        {
            if (_sequence != null)
            {
                if (_sequenceIndex >= _sequence.Count) return null;
                return _sequence[_sequenceIndex++];
            }

            // Free rally: every shot in the pool once, in random order, before any repeats.
            if (_shotBag.Count == 0)
            {
                for (int i = 0; i < shotPool.Count; i++) _shotBag.Add(i);
                for (int i = _shotBag.Count - 1; i > 0; i--)
                {
                    int j = _random.Next(i + 1);
                    int swap = _shotBag[i]; _shotBag[i] = _shotBag[j]; _shotBag[j] = swap;
                }
            }
            int index = _shotBag[_shotBag.Count - 1];
            _shotBag.RemoveAt(_shotBag.Count - 1);
            return shotPool[index];
        }

        /// <summary>
        /// Picks a shot at random, weighted toward the attacking shot that suits the ball the
        /// player is about to receive: smash a high ball, loop or flick a backspin ball, and
        /// otherwise prefer the fast shots.
        /// </summary>
        private TableTennisShot ChooseWinner(Vector3 contact, int player, float incomingTopspin)
        {
            bool high = contact.y > TableHeight + 0.45f;
            bool shortBall = -Direction(player) * contact.z < TableLength * 0.5f - 0.35f;
            bool backspin = incomingTopspin < -1000f;

            float total = 0f;
            float[] weights = new float[shotPool.Count];
            for (int i = 0; i < shotPool.Count; i++)
            {
                TableTennisShot shot = shotPool[i];
                float weight = 1f;
                if (shot.flightTime <= 0.5f) weight += 3f;                       // fast shots win points
                if (shot.flightTime >= 1.2f) weight = 0.4f;                      // lobs rarely do
                if (shot.name == "Smash") weight = high ? 14f : 0.3f;
                if (backspin && shot.topspinRpm >= 3500f) weight += 3f;          // loop the backspin ball
                if (shortBall && shot.name.Contains("flick")) weight += 4f;      // flick the short one
                if (shortBall && shot.name == "Drop shot") weight += 1.5f;
                weights[i] = weight;
                total += weight;
            }

            float pick = (float)_random.NextDouble() * total;
            for (int i = 0; i < weights.Length; i++)
            {
                pick -= weights[i];
                if (pick <= 0f) return shotPool[i];
            }
            return shotPool[shotPool.Count - 1];
        }

        // ------------------------------------------------------------------ rally logic

        private static float Direction(int player) { return player == 0 ? 1f : -1f; }

        private static Vector3 ReadyPosition(int player)
        {
            return new Vector3(0f, TableHeight + 0.22f, -Direction(player) * (TableLength * 0.5f + 0.25f));
        }

        private void Serve()
        {
            Player server = _players[_server];
            if (_sequence == null && playToWin)
            {
                // Match play starts with a real serve, chosen at random.
                List<TableTennisShot> serves = new List<TableTennisShot>();
                foreach (TableTennisShot shot in TableTennisShotLibrary.All)
                    if (shot.isServe) serves.Add(shot);
                server.stroke = serves[_random.Next(serves.Count)];
            }
            else
            {
                server.stroke = NextShot() ?? TableTennisShotLibrary.Feed(ShotFeed.Topspin);
            }
            Vector3 hand = new Vector3(0f, TableHeight + 0.25f, -Direction(_server) * (TableLength * 0.5f + 0.15f));
            ball.Launch(hand, Vector3.zero, Vector3.zero);
            Hit(_server);
        }

        private void FixedUpdate()
        {
            if (!Running) return;
            float dt = Time.fixedDeltaTime;

            if (_finishTimer > 0f)
            {
                _finishTimer -= dt;
                Animate(dt);
                if (_finishTimer <= 0f)
                {
                    if (_sequenceLoop && _sequence != null)
                    {
                        _sequenceIndex = 0;
                        _lastShotPlayed = false;
                        _server = _sequenceFirstHitter;
                        Serve();
                    }
                    else if (SequenceFinished != null)
                    {
                        SequenceFinished();
                    }
                }
                return;
            }

            if (_serveTimer > 0f)
            {
                _serveTimer -= dt;
                if (_serveTimer <= 0f) Serve();
                Animate(dt);
                return;
            }

            _sinceHit += dt;
            BallState state = ball.State;

            if (_bouncedOnReceiverSide && !_lastShotPlayed)
            {
                // The receiver plays the ball at the top of its bounce (or before it gets away).
                bool atApex = state.velocity.y <= 0f;
                bool gettingAway = -Direction(_receiver) * state.position.z > TableLength * 0.5f + 0.45f;
                if (atApex || gettingAway) Hit(_receiver);
            }
            else if (!_bouncedOnReceiverSide && (state.position.y < 0.3f || _sinceHit > 3.5f))
            {
                Fault("the ball missed the table");
            }

            Animate(dt);
        }

        private void OnBounced(BounceInfo info)
        {
            if (!Running || _serveTimer > 0f || _finishTimer > 0f || LastShot == null) return;

            if (info.kind == TableTennisSurface.Kind.Floor)
            {
                if (!_bouncedOnReceiverSide) Fault("the ball went off the table");
                return;
            }
            if (info.kind != TableTennisSurface.Kind.Table) return;

            int side = info.point.z < 0f ? 0 : 1;
            int hitter = LastShot.hitter - 1;
            if (side == hitter)
            {
                // A serve must bounce once on the server's side; anything else is a fault.
                if (LastShot.shot.isServe && !LastShot.ownSideBounce && !LastShot.spinChanged) LastShot.ownSideBounce = true;
                else if (!_bouncedOnReceiverSide) Fault("the ball came down on the hitter's own side");
            }
            else if (!_bouncedOnReceiverSide)
            {
                _bouncedOnReceiverSide = true;
                LastShot.landed = true;
                LastShot.landing = info.point;
                if (ShotLanded != null) ShotLanded(LastShot);
                if (_lastShotPlayed) _finishTimer = 0.9f;
            }
        }

        private void Fault(string reason)
        {
            Faults++;
            LastFault = reason;
            Shots = 0;
            _bouncedOnReceiverSide = false;
            _players[0].preparing = false;
            _players[1].preparing = false;
            if (LastShot != null && LastShot.fault == null && !LastShot.landed)
            {
                LastShot.fault = reason;
                if (ShotLanded != null) ShotLanded(LastShot);
            }

            if (_sequence != null)
            {
                // A scripted sequence ends here (and starts over if it loops).
                _lastShotPlayed = true;
                _finishTimer = 0.9f;
            }
            else
            {
                _server = 1 - _server;
                _serveTimer = 0.7f;
            }
        }

        /// <summary>The given player plays the ball from where it is now.</summary>
        private void Hit(int playerIndex)
        {
            Player player = _players[playerIndex];
            TableTennisTuning tuning = ball.settings.Current;
            float radius = ball.settings.ballRadius;
            float direction = Direction(playerIndex);
            BallState state = ball.State;
            TableTennisShot shot = player.stroke ?? TableTennisShotLibrary.Feed(ShotFeed.Topspin);

            bool goingForIt = _sequence == null && playToWin;
            float across, depth;
            string intent = "";
            if (goingForIt)
            {
                // Go for the winner: as wide as the table allows, on the side the opponent is not,
                // and deep to the baseline unless the shot is a short one.
                Player opponent = _players[1 - playerIndex];
                float opponentX = opponent.body != null ? opponent.body.position.x : opponent.blade.x;
                float away = Mathf.Abs(opponentX) < 0.12f ? (_random.NextDouble() < 0.5 ? -1f : 1f) : -Mathf.Sign(opponentX);
                across = away * Mathf.Lerp(0.5f, 0.66f, (float)_random.NextDouble()) * Mathf.Max(placementVariety, 0.3f);
                depth = shot.isServe || shot.depth < 0.6f ? shot.depth : Mathf.Lerp(1.08f, 1.27f, (float)_random.NextDouble());
                intent = "aimed " + (Mathf.Abs(across) * 100f).ToString("0") + " cm wide to the " + (across > 0f ? "right" : "left") +
                         " and " + (depth < 0.6f ? "short" : "deep") + ", away from Player " + (2 - playerIndex);
            }
            else
            {
                // Alternate sides so the other player has to move across.
                across = _nextSide * Mathf.Lerp(0.2f, 0.55f, (float)_random.NextDouble()) * placementVariety;
                _nextSide = _random.NextDouble() < 0.8 ? -_nextSide : _nextSide;
                depth = Mathf.Clamp(shot.depth, 0.2f, 1.25f);
            }
            Vector3 target = new Vector3(across, TableHeight, direction * depth);

            float topspinRpm = shot.topspinRpm * spinScale;
            float sidespinRpm = shot.sidespinRpm * spinScale;
            float paceFactor = _sequence != null ? 1f : _pace * (goingForIt ? 0.9f : 1f);
            float time = Mathf.Max(shot.flightTime * paceFactor, MinFlightTime);

            ShotOutcome outcome = new ShotOutcome
            {
                shot = shot, hitter = playerIndex + 1, from = state.position, target = target, intent = intent,
            };
            Vector3 spin = TableTennisBall.MakeSpin(target - state.position, topspinRpm, sidespinRpm);
            Vector3 velocity = Vector3.zero;
            bool planned = false;

            if (shot.isServe)
            {
                // A real serve: off the server's own side of the table first.
                planned = SolveServe(state.position, target, spin, direction, radius, tuning, out velocity, out time);
                if (!planned) outcome.spinChanged = true; // falls back to a direct ball below
            }

            if (!planned)
            {
                // Find the fastest version of this shot that still clears the net.
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    spin = TableTennisBall.MakeSpin(target - state.position, topspinRpm, sidespinRpm);
                    velocity = ball.SolveShot(state.position, target, spin, time, tuning);
                    PredictFrom(state.position, velocity, spin, time + 0.5f, PredictedPath);
                    if (ClearsNet(PredictedPath, radius)) break;

                    // Too flat: give it more time (more arc), and as a last resort add topspin.
                    outcome.slowed = true;
                    time *= 1.07f;
                    if (attempt >= 9 && topspinRpm < 2000f)
                    {
                        topspinRpm = 2500f;
                        outcome.spinChanged = true;
                    }
                }
            }
            PathVersion++;

            // What the same launch would do with no spin, for comparison.
            if (!shot.isServe)
            {
                PredictFrom(state.position, velocity, Vector3.zero, time + 1f, _scratch);
                FindBounces(_scratch, _bounces);
                if (_bounces.Count > 0)
                {
                    outcome.hasGhost = true;
                    outcome.ghostLanding = _scratch[_bounces[0]];
                }
            }

            ball.Velocity = velocity;
            ball.Spin = spin;

            outcome.speed = velocity.magnitude;
            outcome.topspinRpm = topspinRpm;
            outcome.sidespinRpm = sidespinRpm;
            outcome.flightTime = time;
            LastShot = outcome;

            Shots++;
            if (Shots > LongestRally) LongestRally = Shots;
            if (FirstShotSpeed <= 0f) FirstShotSpeed = outcome.speed;

            if (_sequence == null)
            {
                CurrentPace = _pace;
                if (speedUp)
                {
                    // A shot that had to be slowed to clear the net is already at its physical
                    // limit, so the rally stops getting faster there.
                    if (outcome.slowed || _pace <= 0.4f) AtLimit = true;
                    else _pace = Mathf.Max(0.4f, _pace * (1f - speedUpPercent / 100f));
                }
            }

            // The blade is on the ball now; follow through along the swing.
            player.preparing = false;
            player.blade = state.position - Vector3.forward * direction * (radius + 0.01f);
            player.followFrom = player.blade;
            player.followTimer = FollowTime;
            player.tilt = shot.batTilt;

            // The other player reads the shot and starts preparing their own.
            _receiver = 1 - playerIndex;
            _bouncedOnReceiverSide = false;
            _sinceHit = 0f;

            Player receiver = _players[_receiver];
            int contactIndex;
            Vector3 contact = ContactPoint(PredictedPath, _receiver, radius, shot.isServe, out contactIndex);
            receiver.stroke = goingForIt ? ChooseWinner(contact, _receiver, topspinRpm) : NextShot();
            if (receiver.stroke == null)
            {
                _lastShotPlayed = true; // nothing left to play: let this one land
                receiver.preparing = false;
                return;
            }
            receiver.contact = contact;
            receiver.timeToContact = contactIndex * PredictionStep / Mathf.Max(tuning.simulationSpeed, 0.01f);
            receiver.preparing = true;
        }

        private void PredictFrom(Vector3 position, Vector3 velocity, Vector3 spin, float duration, List<Vector3> path)
        {
            BallState state;
            state.position = position;
            state.velocity = velocity;
            state.spin = spin;
            ball.Predict(state, path, duration, PredictionStep);
        }

        /// <summary>
        /// Finds a serve: a launch that bounces once on the server's side, clears the net and
        /// comes down as close as possible to the target. Searches where and how quickly the
        /// ball is sent to its first bounce.
        /// </summary>
        private bool SolveServe(Vector3 from, Vector3 target, Vector3 spin, float direction, float radius,
            TableTennisTuning tuning, out Vector3 bestVelocity, out float bestTime)
        {
            bestVelocity = Vector3.zero;
            bestTime = 0.3f;
            float bestScore = float.MaxValue, bestBounce = 0.6f, bestMissX = 0f;
            float aimX = target.x;

            // Coarse search over where the first bounce goes and how quickly it gets there.
            for (int zi = 0; zi < 7; zi++)
                for (int ti = 0; ti < 7; ti++)
                    TryServe(from, target, spin, direction, radius, tuning, Mathf.Lerp(0.3f, 1.05f, zi / 6f),
                        Mathf.Lerp(0.12f, 0.34f, ti / 6f), aimX,
                        ref bestScore, ref bestVelocity, ref bestTime, ref bestBounce, ref bestMissX);
            if (bestScore == float.MaxValue) return false;

            // Refine around the best candidate, and aim off sideways to allow for the curve.
            float bounceStep = 0.125f, timeStep = 0.037f;
            for (int round = 0; round < 4; round++)
            {
                aimX -= bestMissX;
                bounceStep *= 0.5f;
                timeStep *= 0.5f;
                float centreBounce = bestBounce, centreTime = bestTime;
                for (int zi = -1; zi <= 1; zi++)
                    for (int ti = -1; ti <= 1; ti++)
                        TryServe(from, target, spin, direction, radius, tuning, centreBounce + zi * bounceStep,
                            centreTime + ti * timeStep, aimX,
                            ref bestScore, ref bestVelocity, ref bestTime, ref bestBounce, ref bestMissX);
            }

            PredictFrom(from, bestVelocity, spin, 1.4f, PredictedPath);
            return true;
        }

        /// <summary>Evaluates one candidate serve and keeps it if it is legal and closer to the target.</summary>
        private void TryServe(Vector3 from, Vector3 target, Vector3 spin, float direction, float radius, TableTennisTuning tuning,
            float firstBounce, float time, float aimX,
            ref float bestScore, ref Vector3 bestVelocity, ref float bestTime, ref float bestBounce, ref float bestMissX)
        {
            if (firstBounce < 0.2f || firstBounce > TableLength * 0.5f - 0.08f || time < 0.08f) return;
            float t = Mathf.InverseLerp(from.z, target.z, -direction * firstBounce);
            Vector3 first = new Vector3(Mathf.Lerp(from.x, aimX, t), TableHeight, -direction * firstBounce);
            Vector3 velocity = ball.SolveShot(from, first, spin, time, tuning);
            PredictFrom(from, velocity, spin, 1.4f, _scratch);

            FindBounces(_scratch, _bounces);
            if (_bounces.Count < 2) return;
            Vector3 one = _scratch[_bounces[0]], two = _scratch[_bounces[1]];
            if (direction * one.z > -0.05f) return;                          // first bounce must be on own side
            if (direction * two.z < 0.08f) return;                           // second on the far side
            if (Mathf.Abs(two.x) > TableWidth * 0.5f - 0.06f) return;
            if (direction * two.z > TableLength * 0.5f - 0.06f) return;
            if (two.y < TableHeight) return;                                 // it fell past the table
            if (!CrossesNetCleanly(_scratch, _bounces[0], radius)) return;

            Vector3 miss = two - target;
            miss.y = 0f;
            if (miss.magnitude >= bestScore) return;
            bestScore = miss.magnitude;
            bestVelocity = velocity;
            bestTime = time;
            bestBounce = firstBounce;
            bestMissX = miss.x;
        }

        /// <summary>Indices where a predicted path turns from falling to rising: its bounces.</summary>
        private static void FindBounces(List<Vector3> path, List<int> bounces)
        {
            bounces.Clear();
            for (int i = 1; i < path.Count - 1; i++)
                if (path[i].y < path[i - 1].y && path[i + 1].y > path[i].y) bounces.Add(i);
        }

        private static bool CrossesNetCleanly(List<Vector3> path, int fromIndex, float radius)
        {
            for (int i = fromIndex + 1; i < path.Count; i++)
            {
                Vector3 a = path[i - 1], b = path[i];
                if ((a.z < 0f) == (b.z < 0f)) continue;
                float t = a.z / (a.z - b.z);
                return Mathf.Lerp(a.y, b.y, t) - radius > TableHeight + NetHeight + NetMargin;
            }
            return false;
        }

        /// <summary>True if the predicted path crosses the net with room to spare and without bouncing first.</summary>
        private static bool ClearsNet(List<Vector3> path, float radius)
        {
            for (int i = 1; i < path.Count; i++)
            {
                Vector3 a = path[i - 1], b = path[i];
                if (i >= 2 && a.y < path[i - 2].y && b.y > a.y) return false; // bounced before reaching the net
                if ((a.z < 0f) == (b.z < 0f)) continue;

                float t = a.z / (a.z - b.z);
                return Mathf.Lerp(a.y, b.y, t) - radius > TableHeight + NetHeight + NetMargin;
            }
            return false;
        }

        /// <summary>Where the receiver will meet the ball: the top of its bounce on their side.</summary>
        private static Vector3 ContactPoint(List<Vector3> path, int receiver, float radius, bool serve, out int index)
        {
            int bouncesToSkip = serve ? 2 : 1;
            for (int i = 2; i < path.Count; i++)
            {
                if (bouncesToSkip > 0)
                {
                    if (path[i - 1].y < path[i - 2].y && path[i].y > path[i - 1].y) bouncesToSkip--;
                }
                else if (path[i].y < path[i - 1].y)
                {
                    index = i - 1;
                    return path[i - 1] - Vector3.forward * Direction(receiver) * (radius + 0.01f);
                }
            }
            index = path.Count - 1;
            return ReadyPosition(receiver);
        }

        // ------------------------------------------------------------------ body, arm and wrist

        /// <summary>Direction the blade travels through the ball for a stroke, in world space.</summary>
        private static Vector3 SwingDirection(int player, TableTennisShot stroke)
        {
            if (stroke == null) return Vector3.forward * Direction(player);
            float d = Direction(player);
            Vector3 swing = Vector3.right * d * stroke.swing.x + Vector3.up * stroke.swing.y + Vector3.forward * d * stroke.swing.z;
            return swing.sqrMagnitude > 1e-6f ? swing.normalized : Vector3.forward * d;
        }

        private static float StanceZ(int player, Vector3 blade)
        {
            // Stand behind the ball, but never inside the table.
            float behindNet = -Direction(player) * blade.z;
            float stance = Mathf.Clamp(behindNet + 0.5f, TableLength * 0.5f + 0.3f, TableLength * 0.5f + 1f);
            return -Direction(player) * stance;
        }

        private void Animate(float dt)
        {
            foreach (Player player in _players)
            {
                if (player.bat == null) continue;
                float d = Direction(player.index);
                Vector3 swing = SwingDirection(player.index, player.stroke);
                float strokeTilt = player.stroke != null ? player.stroke.batTilt : 0f;
                float wristTarget = 0f;
                float tiltTarget = 0f;

                if (player.followTimer > 0f)
                {
                    // Follow-through: carry on along the swing, slowing down.
                    player.followTimer -= dt;
                    float u = 1f - Mathf.Clamp01(player.followTimer / FollowTime);
                    player.blade = player.followFrom + swing * (FollowLength * (1f - (1f - u) * (1f - u)));
                    wristTarget = WristSnap;
                    tiltTarget = strokeTilt;
                }
                else if (player.preparing)
                {
                    player.timeToContact -= dt;
                    Vector3 backswing = player.contact - swing * BackswingLength;
                    tiltTarget = strokeTilt;
                    if (player.timeToContact > SwingTime)
                    {
                        // Take the bat back and wait, wrist laid back.
                        player.blade = Vector3.MoveTowards(player.blade, backswing, BatReach * dt);
                        wristTarget = WristCock;
                    }
                    else
                    {
                        // Forward swing: accelerate from the backswing position into the ball.
                        float u = 1f - Mathf.Clamp01(player.timeToContact / SwingTime);
                        Vector3 onPath = Vector3.Lerp(backswing, player.contact, u * u);
                        player.blade = Vector3.MoveTowards(player.blade, onPath, (superhuman ? 40f : 12f) * dt);
                        wristTarget = player.timeToContact < 0.07f ? WristSnap : WristCock;
                    }
                }
                else
                {
                    player.blade = Vector3.MoveTowards(player.blade, ReadyPosition(player.index), BatReach * 0.6f * dt);
                }

                // Wrist: a spring pulled toward laid-back, then released just before contact.
                player.wristSpeed += (WristStiffness * (wristTarget - player.wrist) - WristDamping * player.wristSpeed) * dt;
                player.wrist = Mathf.Clamp(player.wrist + player.wristSpeed * dt, -60f, 60f);
                player.tilt = Mathf.MoveTowards(player.tilt, tiltTarget, 200f * dt);

                // The bat pivots at the grip, so flexing the wrist whips the blade along the swing.
                Quaternion baseRotation = Quaternion.LookRotation(Vector3.forward * d) * Quaternion.AngleAxis(player.tilt, Vector3.right);
                Vector3 gripToBlade = baseRotation * Vector3.up * GripToBlade;
                Vector3 wristAxis = Vector3.Cross(gripToBlade, swing);
                if (wristAxis.sqrMagnitude < 1e-6f) wristAxis = baseRotation * Vector3.right;
                Quaternion rotation = Quaternion.AngleAxis(player.wrist, wristAxis.normalized) * baseRotation;
                Vector3 grip = player.blade - gripToBlade;
                player.bat.rotation = rotation;
                player.bat.position = grip + rotation * Vector3.up * GripToBlade;

                AnimateBody(player, grip, d, dt);
            }
        }

        private void AnimateBody(Player player, Vector3 grip, float d, float dt)
        {
            if (player.body == null) return;

            // Feet: move across and in or out to get behind the ball. Forehands are played
            // with the ball on the playing-arm side, backhands in front of the body.
            Vector3 aim = player.preparing ? player.contact : player.blade;
            bool backhand = player.stroke != null && player.stroke.backhand && (player.preparing || player.followTimer > 0f);
            Vector3 stance = player.body.position;
            float sideLimit = superhuman ? 2.6f : 1.2f;
            float side = Mathf.Clamp(aim.x, -sideLimit, sideLimit) - d * (backhand ? 0.02f : 0.25f);
            stance.x = Mathf.MoveTowards(stance.x, side, PlayerSpeed * dt);
            stance.z = Mathf.MoveTowards(stance.z, StanceZ(player.index, aim), PlayerSpeed * dt);
            stance.y = 0f;
            player.body.position = stance;

            // Torso: stay upright while the ball is within easy reach; lean for the stretch beyond that.
            Quaternion facing = Quaternion.LookRotation(Vector3.forward * d);
            Vector3 hips = stance + Vector3.up * 0.95f;
            Vector3 reach = grip - hips;
            reach.y = 0f;
            float beyond = Mathf.Clamp(reach.magnitude - 0.4f, 0f, 0.6f);
            Vector3 leanDirection = Vector3.up + reach.normalized * (beyond * 0.6f);
            Quaternion lean = Quaternion.FromToRotation(Vector3.up, leanDirection.normalized);
            player.body.rotation = Quaternion.Slerp(player.body.rotation, lean * facing, 10f * dt);

            if (player.arm == null || player.arm.Length < 3) return;

            // Arm: shoulder to grip, with the elbow below and outside the line between them.
            Vector3 shoulder = player.body.TransformPoint(ShoulderLocal);
            Vector3 toGrip = grip - shoulder;
            float distance = Mathf.Max(toGrip.magnitude, 0.05f);
            Vector3 along = toGrip / distance;
            float stretch = Mathf.Max(1f, distance / (UpperArm + Forearm - 0.005f)); // a full stretch lengthens the arm slightly
            float upper = UpperArm * stretch, fore = Forearm * stretch;
            float a = (upper * upper - fore * fore + distance * distance) / (2f * distance);
            float h = Mathf.Sqrt(Mathf.Max(upper * upper - a * a, 0f));
            Vector3 pole = Vector3.down + player.body.right * 0.6f - player.body.forward * 0.3f;
            pole -= along * Vector3.Dot(pole, along);
            Vector3 elbow = shoulder + along * a + pole.normalized * h;

            PlaceLimb(player.arm[0], shoulder, elbow, 0.075f);
            PlaceLimb(player.arm[1], elbow, grip, 0.06f);
            player.arm[2].position = grip;
        }

        /// <summary>Stretches a unit cylinder (2 units tall, as Unity's is) between two points.</summary>
        private static void PlaceLimb(Transform limb, Vector3 from, Vector3 to, float thickness)
        {
            Vector3 span = to - from;
            float length = span.magnitude;
            limb.position = (from + to) * 0.5f;
            if (length > 1e-4f) limb.rotation = Quaternion.FromToRotation(Vector3.up, span / length);
            limb.localScale = new Vector3(thickness, length * 0.5f, thickness);
        }
    }
}
