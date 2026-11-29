using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TableTennisPhysics.TestBench
{
    public class ShotRequest
    {
        public string mode = "placed";      // placed | raw | drop | racket
        public float topspinRpm = 3000f;    // negative = backspin
        public float sidespinRpm = 0f;      // positive curves right
        public float startHeight = 0.3f;    // above the table, metres

        // placed
        public float flightTime = 0.55f;
        public float targetX = 0f;
        public float targetZ = 0.75f;

        // raw
        public float speed = 9f;
        public float elevationDeg = 8f;

        // drop
        public float dropHeight = 0.3f;

        // racket
        public float racketSpeed = 6f;      // forward swing speed, m/s
        public float racketBrush = 3f;      // upward (+) or downward (-) swing speed, m/s
        public float racketTiltDeg = 20f;   // + closed (face down), - open (face up)
        public float racketSide = 0f;       // sideways swing speed, m/s (+ is to the right)
    }

    public class SimRequest
    {
        public float style = 0f;
        public Dictionary<string, float> realistic;
        public Dictionary<string, float> arcade;
        public ShotRequest shot = new ShotRequest();
        public float duration = 3f;
    }

    public class BounceRecord
    {
        public float t;
        public string kind;
        public float x, y, z;
        public float impact;        // closing speed, m/s
        public float speedAfter;    // m/s
        public float forwardAfter;  // +z velocity after, m/s
        public float topspinAfter;  // rpm, signed
    }

    public class SimResult
    {
        // Each point: [t, x, y, z, speed, topspinRpm, sidespinRpm]
        public List<float[]> points = new List<float[]>();
        public List<BounceRecord> bounces = new List<BounceRecord>();
        // Racket mode only. Each point: [t, x, y, z]
        public List<float[]> racket = new List<float[]>();
        public float racketTiltDeg;
        public string verdict = "";
        public float netClearanceCm = float.NaN;   // ball bottom above net top when crossing
        public float maxHeightCm;                  // ball centre above the table
        public float landingErrorCm = float.NaN;   // placed mode: miss distance from the target
        public float[] target;                     // placed/racket mode: [x, z]
    }

    /// <summary>Builds a regulation table in the shim scene and runs one shot through the real engine.</summary>
    public static class Simulation
    {
        public const float TableHeight = 0.76f;
        public const float TableLength = 2.74f;
        public const float TableWidth = 1.525f;
        public const float NetHeight = 0.1525f;

        public static SimResult Run(SimRequest request)
        {
            ShotRequest shot = request.shot ?? new ShotRequest();
            SimResult result = new SimResult();

            Scene.Clear();
            Time.fixedDeltaTime = 0.02f;

            TableTennisPhysicsSettings settings = ScriptableObject.CreateInstance<TableTennisPhysicsSettings>();
            settings.style = Mathf.Clamp01(request.style);
            ApplyTuning(settings.realistic, request.realistic);
            ApplyTuning(settings.arcade, request.arcade);
            TableTennisTuning tuning = settings.Current;
            float radius = settings.ballRadius;

            MakeBox("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(12f, 0.1f, 12f), TableTennisSurface.Kind.Floor);
            MakeBox("Table", new Vector3(0f, TableHeight - 0.015f, 0f), new Vector3(TableWidth, 0.03f, TableLength), TableTennisSurface.Kind.Table);
            MakeBox("Net", new Vector3(0f, TableHeight + NetHeight * 0.5f, 0f), new Vector3(1.83f, NetHeight, 0.005f), TableTennisSurface.Kind.Net);

            GameObject ballObject = new GameObject("Ball");
            TableTennisBall ball = ballObject.AddComponent<TableTennisBall>();
            ball.settings = settings;

            ball.Bounced += info =>
            {
                BallState s = ball.State;
                float t = Time.fixedTime - Time.fixedDeltaTime * 0.5f;
                Vector3 center = info.point + info.normal * radius;
                result.points.Add(Sample(t, center, s));
                result.bounces.Add(new BounceRecord
                {
                    t = t,
                    kind = info.kind.ToString(),
                    x = info.point.x, y = info.point.y, z = info.point.z,
                    impact = info.impactSpeed,
                    speedAfter = s.velocity.magnitude,
                    forwardAfter = s.velocity.z,
                    topspinAfter = Topspin(s),
                });
            };

            Vector3 start = new Vector3(0f, TableHeight + Mathf.Max(shot.startHeight, radius + 0.005f), -TableLength * 0.5f - 0.2f);
            Vector3 spin = TableTennisBall.MakeSpin(Vector3.forward, shot.topspinRpm, shot.sidespinRpm);

            Transform racket = null;
            Vector3 racketVelocity = Vector3.zero;
            const float swingDuration = 0.3f;

            switch (shot.mode)
            {
                case "raw":
                {
                    float elevation = shot.elevationDeg * Mathf.Deg2Rad;
                    Vector3 velocity = new Vector3(0f, MathF.Sin(elevation), MathF.Cos(elevation)) * shot.speed;
                    ball.Launch(start, velocity, spin);
                    break;
                }
                case "drop":
                {
                    Vector3 from = new Vector3(0f, TableHeight + radius + Mathf.Max(shot.dropHeight, 0.01f), TableLength * 0.25f);
                    ball.Launch(from, Vector3.zero, spin);
                    break;
                }
                case "racket":
                {
                    // The ball is dropped; the racket swings through the point it will have fallen to.
                    const float hitTime = 0.16f;
                    ball.Launch(start, Vector3.zero, spin);

                    Quaternion rotation = Quaternion.AngleAxis(shot.racketTiltDeg, Vector3.right);
                    Vector3 faceNormal = rotation * Vector3.forward;
                    racketVelocity = Vector3.forward * shot.racketSpeed + Vector3.up * shot.racketBrush + Vector3.right * shot.racketSide;

                    float ballTime = hitTime * tuning.simulationSpeed;
                    Vector3 ballAtHit = start + Physics.gravity * (0.5f * tuning.gravityScale * ballTime * ballTime);

                    GameObject target = new GameObject("AimTarget");
                    target.transform.position = new Vector3(shot.targetX, TableHeight, shot.targetZ);
                    result.target = new[] { shot.targetX, shot.targetZ };

                    GameObject racketObject = new GameObject("Racket");
                    racket = racketObject.transform;
                    racket.rotation = rotation;
                    racket.position = ballAtHit - faceNormal * (radius + 0.006f) - racketVelocity * hitTime;
                    racketObject.AddComponent<BoxCollider>().size = new Vector3(0.16f, 0.16f, 0.01f);
                    TableTennisSurface surface = racketObject.AddComponent<TableTennisSurface>();
                    surface.kind = TableTennisSurface.Kind.Racket;
                    surface.trackMotion = true;
                    surface.aimTarget = target.transform;
                    surface.ResetMotion();
                    result.racketTiltDeg = shot.racketTiltDeg;
                    result.racket.Add(new[] { 0f, racket.position.x, racket.position.y, racket.position.z });
                    break;
                }
                default: // placed
                {
                    Vector3 target = new Vector3(shot.targetX, TableHeight, shot.targetZ);
                    result.target = new[] { shot.targetX, shot.targetZ };
                    ball.Launch(start, Vector3.zero, Vector3.zero);
                    ball.HitToward(target, shot.flightTime, shot.topspinRpm, shot.sidespinRpm);
                    break;
                }
            }

            result.points.Add(Sample(0f, ball.State.position, ball.State));

            int steps = (int)(Mathf.Clamp(request.duration, 0.5f, 10f) / Time.fixedDeltaTime);
            int floorBounces = 0;
            for (int i = 0; i < steps; i++)
            {
                if (racket != null && Time.fixedTime < swingDuration)
                    racket.position += racketVelocity * Time.fixedDeltaTime;

                int bouncesBefore = result.bounces.Count;
                Scene.FixedStep();

                BallState s = ball.State;
                result.points.Add(Sample(Time.fixedTime, s.position, s));
                if (racket != null)
                    result.racket.Add(new[] { Time.fixedTime, racket.position.x, racket.position.y, racket.position.z });

                for (int b = bouncesBefore; b < result.bounces.Count; b++)
                    if (result.bounces[b].kind == "Floor") floorBounces++;

                bool swingDone = racket == null || Time.fixedTime > swingDuration + 0.1f;
                if (swingDone && (floorBounces >= 2 || Mathf.Abs(s.position.z) > 6f || Mathf.Abs(s.position.x) > 6f)) break;
                if (float.IsNaN(s.position.x) || float.IsNaN(s.position.y) || float.IsNaN(s.position.z))
                {
                    result.verdict = "ERROR: simulation produced NaN";
                    return result;
                }
            }

            Summarise(result, shot, radius);
            return result;
        }

        /// <summary>Signed topspin in rpm relative to the ball's direction of travel (negative = backspin).</summary>
        private static float Topspin(BallState s)
        {
            Vector3 forward = s.velocity;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            Vector3 axis = Vector3.Cross(Vector3.up, forward).normalized;
            return Vector3.Dot(s.spin, axis) * TableTennisBall.RadToRpm;
        }

        private static float[] Sample(float t, Vector3 position, BallState s)
        {
            return new[]
            {
                t, position.x, position.y, position.z,
                s.velocity.magnitude, Topspin(s), s.spin.y * TableTennisBall.RadToRpm,
            };
        }

        private static void Summarise(SimResult result, ShotRequest shot, float radius)
        {
            float maxY = float.MinValue;
            for (int i = 0; i < result.points.Count; i++)
            {
                float[] p = result.points[i];
                if (p[2] > maxY) maxY = p[2];
                if (i == 0 || !float.IsNaN(result.netClearanceCm)) continue;
                float[] q = result.points[i - 1];
                if (q[3] < 0f && p[3] >= 0f)
                {
                    float f = -q[3] / (p[3] - q[3]);
                    float yAtNet = q[2] + (p[2] - q[2]) * f;
                    result.netClearanceCm = (yAtNet - radius - (TableHeight + NetHeight)) * 100f;
                }
            }
            result.maxHeightCm = (maxY - TableHeight) * 100f;

            bool touchedNet = false;
            BounceRecord landing = null;
            foreach (BounceRecord bounce in result.bounces)
            {
                if (bounce.kind == "Net") touchedNet = true;
                if (bounce.kind == "Table" || bounce.kind == "Floor") { landing = bounce; break; }
            }

            if (shot.mode == "drop")
                result.verdict = "Drop test";
            else if (landing == null)
                result.verdict = "Still in the air at the end of the run";
            else if (landing.kind == "Floor")
                result.verdict = touchedNet ? "OUT - hit the net and missed the table" : "OUT - missed the table";
            else if (landing.z < 0f)
                result.verdict = touchedNet ? "FAULT - into the net" : "FAULT - bounced on own side";
            else
                result.verdict = touchedNet ? "IN - clipped the net" : "IN";

            if (result.target != null && landing != null && landing.kind == "Table")
            {
                float dx = landing.x - result.target[0];
                float dz = landing.z - result.target[1];
                result.landingErrorCm = MathF.Sqrt(dx * dx + dz * dz) * 100f;
            }
        }

        private static void MakeBox(string name, Vector3 center, Vector3 size, TableTennisSurface.Kind kind)
        {
            GameObject box = new GameObject(name);
            box.transform.position = center;
            box.AddComponent<BoxCollider>().size = size;
            box.AddComponent<TableTennisSurface>().kind = kind;
        }

        private static void ApplyTuning(TableTennisTuning tuning, Dictionary<string, float> values)
        {
            if (values == null) return;
            foreach (KeyValuePair<string, float> pair in values)
            {
                FieldInfo field = typeof(TableTennisTuning).GetField(pair.Key);
                if (field == null || field.FieldType != typeof(float)) continue;
                float value = pair.Value;
                RangeAttribute range = field.GetCustomAttribute<RangeAttribute>();
                if (range != null) value = Mathf.Clamp(value, range.min, range.max);
                field.SetValue(tuning, value);
            }
        }

        /// <summary>Slider metadata read from the engine's own [Range]/[Tooltip]/[Header] attributes.</summary>
        public static object Schema()
        {
            List<object> sliders = new List<object>();
            Dictionary<string, float> realistic = new Dictionary<string, float>();
            Dictionary<string, float> arcade = new Dictionary<string, float>();
            TableTennisTuning realisticPreset = TableTennisTuning.Realistic();
            TableTennisTuning arcadePreset = TableTennisTuning.Arcade();
            string header = "";

            foreach (FieldInfo field in typeof(TableTennisTuning).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.FieldType != typeof(float)) continue;
                RangeAttribute range = field.GetCustomAttribute<RangeAttribute>();
                if (range == null) continue;
                HeaderAttribute headerAttribute = field.GetCustomAttribute<HeaderAttribute>();
                if (headerAttribute != null) header = headerAttribute.header;
                TooltipAttribute tooltip = field.GetCustomAttribute<TooltipAttribute>();

                sliders.Add(new
                {
                    name = field.Name,
                    header,
                    min = range.min,
                    max = range.max,
                    tooltip = tooltip != null ? tooltip.tooltip : "",
                });
                realistic[field.Name] = (float)field.GetValue(realisticPreset);
                arcade[field.Name] = (float)field.GetValue(arcadePreset);
            }

            return new
            {
                sliders,
                realistic,
                arcade,
                table = new { height = TableHeight, length = TableLength, width = TableWidth, netHeight = NetHeight },
            };
        }
    }
}
