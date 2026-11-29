using System;
using System.Collections.Generic;
using System.Globalization;

namespace TableTennisPhysics.TestBench
{
    /// <summary>
    /// Headless sanity checks that run the real engine sources without Unity.
    /// Run with: dotnet run --project TestBench
    /// </summary>
    public static class Program
    {
        private static int _failures;

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

            // 1. Regulation bounce: dropped from 30 cm a ball should rebound to about 23 cm.
            SimResult drop = Shot(0f, s => { s.mode = "drop"; s.dropHeight = 0.30f; s.topspinRpm = 0f; });
            float rebound = ApexAfterFirstBounce(drop) - Simulation.TableHeight - 0.02f;
            Check("30 cm drop rebounds 20-26 cm", rebound > 0.20f && rebound < 0.26f, (rebound * 100f).ToString("0.0") + " cm");

            // 2. Magnus: same launch, topspin lands shortest, backspin longest.
            float top = FirstLanding(Raw(0f, 3500f, 0f)).z;
            float flat = FirstLanding(Raw(0f, 0f, 0f)).z;
            float back = FirstLanding(Raw(0f, -3500f, 0f)).z;
            Check("topspin dips, backspin floats", top < flat - 0.05f && flat < back - 0.05f,
                "landing z: top " + top.ToString("0.00") + ", flat " + flat.ToString("0.00") + ", back " + back.ToString("0.00"));

            // 3. Sidespin curves to the right when positive.
            float sideX = FirstLanding(Raw(0f, 0f, 3500f)).x;
            Check("positive sidespin curves right", sideX > 0.03f, "landing x " + sideX.ToString("0.000"));

            // 4. Bounce: topspin leaves the table faster forward than backspin.
            float topKick = FirstLanding(Raw(0f, 3500f, 0f)).forwardAfter;
            float backKick = FirstLanding(Raw(0f, -3500f, 0f)).forwardAfter;
            Check("topspin kicks forward off the table", topKick > backKick + 0.5f,
                "forward speed after bounce: top " + topKick.ToString("0.0") + ", back " + backKick.ToString("0.0"));

            // 5. Placed shots land on the target at both ends of the style slider.
            foreach (float style in new[] { 0f, 0.5f, 1f })
            {
                SimResult placed = Shot(style, s => { s.mode = "placed"; s.topspinRpm = 3000f; s.sidespinRpm = 1000f; s.targetX = 0.3f; s.targetZ = 0.9f; });
                Check("placed shot lands on target (style " + style.ToString("0.0") + ")",
                    placed.landingErrorCm < 3f && placed.verdict.StartsWith("IN"),
                    placed.verdict + ", error " + placed.landingErrorCm.ToString("0.0") + " cm");
            }

            // 6. Arcade exaggerates spin: the same topspin launch dips shorter than realistic,
            //    relative to a no-spin launch in the same style.
            float realGap = FirstLanding(Raw(0f, 0f, 0f)).z - FirstLanding(Raw(0f, 3500f, 0f)).z;
            float arcadeGap = FirstLanding(Raw(1f, 0f, 0f)).z - FirstLanding(Raw(1f, 3500f, 0f)).z;
            Check("arcade style exaggerates the topspin dip", arcadeGap > realGap,
                "dip: realistic " + (realGap * 100f).ToString("0") + " cm, arcade " + (arcadeGap * 100f).ToString("0") + " cm");

            // 7. Racket: a closed racket brushing upward sends the ball forward with topspin.
            SimResult swing = Shot(0f, s => { s.mode = "racket"; s.topspinRpm = 0f; s.racketSpeed = 6f; s.racketBrush = 4f; s.racketTiltDeg = 25f; });
            BounceRecord racketHit = swing.bounces.Find(b => b.kind == "Racket");
            Check("brushing swing produces topspin", racketHit != null && racketHit.topspinAfter > 800f && racketHit.forwardAfter > 3f,
                racketHit == null ? "racket never touched the ball"
                    : "after hit: " + racketHit.topspinAfter.ToString("0") + " rpm, forward " + racketHit.forwardAfter.ToString("0.0") + " m/s");

            // 8. A chopping swing with an open racket produces backspin.
            SimResult chop = Shot(0f, s => { s.mode = "racket"; s.topspinRpm = 0f; s.racketSpeed = 5f; s.racketBrush = -3f; s.racketTiltDeg = -25f; });
            BounceRecord chopHit = chop.bounces.Find(b => b.kind == "Racket");
            Check("chopping swing produces backspin", chopHit != null && chopHit.topspinAfter < -800f,
                chopHit == null ? "racket never touched the ball" : "after hit: " + chopHit.topspinAfter.ToString("0") + " rpm");

            // 9. Full aim assist steers a racket shot onto its target.
            SimResult assisted = Shot(1f, s => { s.mode = "racket"; s.racketSpeed = 6f; s.racketBrush = 3f; s.racketTiltDeg = 20f; s.targetX = -0.3f; s.targetZ = 0.8f; },
                arcade: new Dictionary<string, float> { { "aimAssist", 1f } });
            Check("aim assist 1.0 lands a racket shot on target", assisted.landingErrorCm < 5f,
                assisted.verdict + ", error " + assisted.landingErrorCm.ToString("0.0") + " cm");

            // 10. The ball settles on the floor instead of sinking or exploding.
            SimResult rest = Shot(0f, s => { s.mode = "raw"; s.speed = 6f; s.elevationDeg = 10f; }, duration: 10f, stopEarly: false);
            float[] last = rest.points[rest.points.Count - 1];
            Check("ball comes to rest on a surface", last[2] > 0.015f && last[2] < 0.9f && last[4] < 12f,
                "final height " + (last[2] * 100f).ToString("0.0") + " cm, speed " + last[4].ToString("0.00") + " m/s");

            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : _failures + " CHECK(S) FAILED");
            return _failures == 0 ? 0 : 1;
        }

        private static SimResult Raw(float style, float topspinRpm, float sidespinRpm)
        {
            return Shot(style, s =>
            {
                s.mode = "raw";
                s.speed = 8f;
                s.elevationDeg = 14f;
                s.topspinRpm = topspinRpm;
                s.sidespinRpm = sidespinRpm;
            });
        }

        private static SimResult Shot(float style, Action<ShotRequest> configure, float duration = 3f,
            bool stopEarly = true, Dictionary<string, float> arcade = null)
        {
            SimRequest request = new SimRequest { style = style, duration = duration, arcade = arcade };
            configure(request.shot);
            return Simulation.Run(request);
        }

        private static BounceRecord FirstLanding(SimResult result)
        {
            foreach (BounceRecord bounce in result.bounces)
                if (bounce.kind == "Table" || bounce.kind == "Floor") return bounce;
            return new BounceRecord { kind = "None", z = float.NaN, x = float.NaN };
        }

        private static float ApexAfterFirstBounce(SimResult result)
        {
            if (result.bounces.Count == 0) return float.NaN;
            float from = result.bounces[0].t;
            float until = result.bounces.Count > 1 ? result.bounces[1].t : float.MaxValue;
            float apex = float.MinValue;
            foreach (float[] p in result.points)
                if (p[0] > from && p[0] < until && p[2] > apex) apex = p[2];
            return apex;
        }

        private static void Check(string name, bool passed, string detail)
        {
            if (!passed) _failures++;
            Console.WriteLine((passed ? "PASS  " : "FAIL  ") + name + "  [" + detail + "]");
        }
    }
}
