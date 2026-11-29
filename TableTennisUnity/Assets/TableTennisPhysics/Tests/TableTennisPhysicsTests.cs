using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace TableTennisPhysics.Tests
{
    /// <summary>
    /// Play Mode tests that run the engine against Unity's real colliders.
    /// Run them from Rider's Unit Tests window, from Unity's Test Runner window,
    /// or with Tools/run-unity-tests.sh.
    /// </summary>
    public class TableTennisPhysicsTests
    {
        private const float TableHeight = 0.76f;
        private const float TableLength = 2.74f;
        private const float TableWidth = 1.525f;
        private const float NetHeight = 0.1525f;

        private readonly List<GameObject> _spawned = new List<GameObject>();
        private readonly List<BounceInfo> _bounces = new List<BounceInfo>();
        private readonly List<Vector3> _velocityAfterBounce = new List<Vector3>();
        private readonly List<float> _topspinAfterBounce = new List<float>();
        private TableTennisPhysicsSettings _settings;
        private TableTennisBall _ball;
        private float _savedTimeScale;

        [SetUp]
        public void SetUp()
        {
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 10f; // run the simulation faster than real time

            _settings = ScriptableObject.CreateInstance<TableTennisPhysicsSettings>();

            MakeBox("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(12f, 0.1f, 12f), TableTennisSurface.Kind.Floor);
            MakeBox("Table", new Vector3(0f, TableHeight - 0.015f, 0f), new Vector3(TableWidth, 0.03f, TableLength), TableTennisSurface.Kind.Table);
            MakeBox("Net", new Vector3(0f, TableHeight + NetHeight * 0.5f, 0f), new Vector3(1.83f, NetHeight, 0.005f), TableTennisSurface.Kind.Net);

            GameObject ballObject = new GameObject("Ball");
            _spawned.Add(ballObject);
            _ball = ballObject.AddComponent<TableTennisBall>();
            _ball.settings = _settings;
            _ball.simulate = false;
            _ball.Bounced += info =>
            {
                _bounces.Add(info);
                _velocityAfterBounce.Add(_ball.Velocity);
                _topspinAfterBounce.Add(_ball.TopspinRpm);
            };

            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = _savedTimeScale;
            foreach (GameObject spawned in _spawned) Object.Destroy(spawned);
            _spawned.Clear();
            _bounces.Clear();
            _velocityAfterBounce.Clear();
            _topspinAfterBounce.Clear();
            Object.Destroy(_settings);
        }

        [UnityTest]
        public IEnumerator DropFrom30cm_ReboundsAbout23cm()
        {
            float radius = _settings.ballRadius;
            _ball.Launch(new Vector3(0f, TableHeight + radius + 0.30f, 0.6f), Vector3.zero, Vector3.zero);

            yield return RunUntilBounce(TableTennisSurface.Kind.Table, 2f);
            Assert.AreEqual(1, _bounces.Count, "ball never reached the table");

            float apex = 0f;
            for (int i = 0; i < 40; i++)
            {
                yield return new WaitForFixedUpdate();
                apex = Mathf.Max(apex, _ball.State.position.y);
            }
            float rebound = apex - TableHeight - radius;
            Assert.That(rebound, Is.InRange(0.20f, 0.26f), "rebound height in metres");
        }

        [UnityTest]
        public IEnumerator Topspin_LandsShorterThanBackspin()
        {
            float topspinZ = 0f, flatZ = 0f, backspinZ = 0f;
            yield return LandingOfRawLaunch(3500f, z => topspinZ = z);
            yield return LandingOfRawLaunch(0f, z => flatZ = z);
            yield return LandingOfRawLaunch(-3500f, z => backspinZ = z);

            Assert.Less(topspinZ, flatZ - 0.05f, "topspin should dip and land shorter than no spin");
            Assert.Less(flatZ, backspinZ - 0.05f, "backspin should float and land longer than no spin");
        }

        [UnityTest]
        public IEnumerator Sidespin_CurvesRightWhenPositive()
        {
            Launch(8f, 14f, 0f, 3500f);
            yield return RunUntilLanding(3f);
            Assert.Greater(_bounces[_bounces.Count - 1].point.x, 0.03f);
        }

        [UnityTest]
        public IEnumerator Topspin_KicksForwardOffTheTable()
        {
            Launch(8f, 14f, 3500f, 0f);
            yield return RunUntilLanding(3f);
            float topspinForward = _velocityAfterBounce[_velocityAfterBounce.Count - 1].z;

            ResetRecords();
            Launch(8f, 14f, -3500f, 0f);
            yield return RunUntilLanding(3f);
            float backspinForward = _velocityAfterBounce[_velocityAfterBounce.Count - 1].z;

            Assert.Greater(topspinForward, backspinForward + 0.5f);
        }

        [UnityTest]
        public IEnumerator PlacedShot_LandsOnTarget_Realistic()
        {
            yield return PlacedShotLandsOnTarget(0f);
        }

        [UnityTest]
        public IEnumerator PlacedShot_LandsOnTarget_Arcade()
        {
            yield return PlacedShotLandsOnTarget(1f);
        }

        [UnityTest]
        public IEnumerator BrushingSwing_ProducesTopspin()
        {
            yield return Swing(6f, 4f, 25f);
            int hit = _bounces.FindIndex(b => b.kind == TableTennisSurface.Kind.Racket);
            Assert.GreaterOrEqual(hit, 0, "racket never touched the ball");
            Assert.Greater(_topspinAfterBounce[hit], 800f, "topspin in rpm after the hit");
            Assert.Greater(_velocityAfterBounce[hit].z, 3f, "forward speed after the hit");
        }

        [UnityTest]
        public IEnumerator ChoppingSwing_ProducesBackspin()
        {
            yield return Swing(5f, -3f, -25f);
            int hit = _bounces.FindIndex(b => b.kind == TableTennisSurface.Kind.Racket);
            Assert.GreaterOrEqual(hit, 0, "racket never touched the ball");
            Assert.Less(_topspinAfterBounce[hit], -800f, "spin in rpm after the hit");
        }

        // ------------------------------------------------------------------ helpers

        private Vector3 StartPoint
        {
            get { return new Vector3(0f, TableHeight + 0.3f, -TableLength * 0.5f - 0.2f); }
        }

        private void Launch(float speed, float elevationDeg, float topspinRpm, float sidespinRpm)
        {
            float elevation = elevationDeg * Mathf.Deg2Rad;
            Vector3 velocity = new Vector3(0f, Mathf.Sin(elevation), Mathf.Cos(elevation)) * speed;
            _ball.Launch(StartPoint, velocity, TableTennisBall.MakeSpin(Vector3.forward, topspinRpm, sidespinRpm));
        }

        private IEnumerator LandingOfRawLaunch(float topspinRpm, System.Action<float> result)
        {
            ResetRecords();
            Launch(8f, 14f, topspinRpm, 0f);
            yield return RunUntilLanding(3f);
            Assert.IsNotEmpty(_bounces, "ball never landed");
            result(_bounces[_bounces.Count - 1].point.z);
        }

        private IEnumerator PlacedShotLandsOnTarget(float style)
        {
            _settings.style = style;
            Vector3 target = new Vector3(0.3f, TableHeight, 0.9f);
            _ball.Launch(StartPoint, Vector3.zero, Vector3.zero);
            _ball.HitToward(target, 0.55f, 3000f, 1000f);

            yield return RunUntilLanding(3f);
            Assert.IsNotEmpty(_bounces, "ball never landed");
            BounceInfo landing = _bounces[_bounces.Count - 1];
            Assert.AreEqual(TableTennisSurface.Kind.Table, landing.kind);
            Vector3 miss = landing.point - target;
            miss.y = 0f;
            Assert.Less(miss.magnitude, 0.03f, "distance from target in metres");
        }

        private IEnumerator Swing(float forwardSpeed, float brush, float tiltDeg)
        {
            const float hitTime = 0.16f;
            float radius = _settings.ballRadius;
            _ball.Launch(StartPoint, Vector3.zero, Vector3.zero);

            Quaternion rotation = Quaternion.AngleAxis(tiltDeg, Vector3.right);
            Vector3 faceNormal = rotation * Vector3.forward;
            Vector3 velocity = Vector3.forward * forwardSpeed + Vector3.up * brush;
            Vector3 ballAtHit = StartPoint + Physics.gravity * (0.5f * hitTime * hitTime);

            GameObject racket = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _spawned.Add(racket);
            racket.name = "Racket";
            racket.transform.localScale = new Vector3(0.16f, 0.16f, 0.01f);
            racket.transform.rotation = rotation;
            racket.transform.position = ballAtHit - faceNormal * (radius + 0.006f) - velocity * hitTime;
            TableTennisSurface surface = racket.AddComponent<TableTennisSurface>();
            surface.kind = TableTennisSurface.Kind.Racket;
            surface.trackMotion = true;
            surface.ResetMotion();
            Physics.SyncTransforms();

            // Move the racket right after each physics step so it is in place for the next one.
            for (int step = 0; step < 15; step++)
            {
                yield return new WaitForFixedUpdate();
                racket.transform.position += velocity * Time.fixedDeltaTime;
            }
            for (int step = 0; step < 10; step++) yield return new WaitForFixedUpdate();
        }

        /// <summary>Steps until the ball first lands on the table or floor (net touches are skipped).</summary>
        private IEnumerator RunUntilLanding(float timeoutSeconds)
        {
            int steps = Mathf.CeilToInt(timeoutSeconds / Time.fixedDeltaTime);
            for (int i = 0; i < steps; i++)
            {
                yield return new WaitForFixedUpdate();
                if (_bounces.Count == 0) continue;
                TableTennisSurface.Kind kind = _bounces[_bounces.Count - 1].kind;
                if (kind == TableTennisSurface.Kind.Table || kind == TableTennisSurface.Kind.Floor) yield break;
            }
        }

        private IEnumerator RunUntilBounce(TableTennisSurface.Kind kind, float timeoutSeconds)
        {
            int steps = Mathf.CeilToInt(timeoutSeconds / Time.fixedDeltaTime);
            for (int i = 0; i < steps; i++)
            {
                yield return new WaitForFixedUpdate();
                if (_bounces.Count > 0 && _bounces[_bounces.Count - 1].kind == kind) yield break;
            }
        }

        private void ResetRecords()
        {
            _bounces.Clear();
            _velocityAfterBounce.Clear();
            _topspinAfterBounce.Clear();
        }

        private void MakeBox(string name, Vector3 center, Vector3 size, TableTennisSurface.Kind kind)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _spawned.Add(box);
            box.name = name;
            box.transform.position = center;
            box.transform.localScale = size;
            box.AddComponent<TableTennisSurface>().kind = kind;
        }
    }
}
