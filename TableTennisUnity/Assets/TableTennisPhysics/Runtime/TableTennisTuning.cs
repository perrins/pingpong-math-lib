using System;
using UnityEngine;

namespace TableTennisPhysics
{
    /// <summary>
    /// One complete set of "feel" sliders. The settings asset holds two of these
    /// (realistic and arcade) and blends between them with a single style slider.
    /// A value of 1 on any "Scale" slider means physically correct.
    /// </summary>
    [Serializable]
    public class TableTennisTuning
    {
        [Header("Flight")]
        [Tooltip("Multiplier on gravity. Below 1 gives a floatier, slower-dropping ball.")]
        [Range(0.2f, 2f)] public float gravityScale = 1f;

        [Tooltip("Multiplier on air drag. Real table tennis balls lose speed very quickly.")]
        [Range(0f, 2f)] public float dragScale = 1f;

        [Tooltip("Multiplier on the Magnus force: how hard topspin dips, backspin floats and sidespin curves.")]
        [Range(0f, 4f)] public float magnusScale = 1f;

        [Tooltip("How fast spin dies in the air (fraction lost per second).")]
        [Range(0f, 2f)] public float spinDecay = 0.15f;

        [Tooltip("Time scale applied to the ball only. Below 1 slows rallies down without changing the shape of the flight.")]
        [Range(0.25f, 1.5f)] public float simulationSpeed = 1f;

        [Header("Table bounce")]
        [Tooltip("Bounciness of the table. A regulation ball/table is about 0.88.")]
        [Range(0.5f, 1f)] public float tableRestitution = 0.88f;

        [Tooltip("Grip between ball and table. Higher makes spin bite harder on the bounce.")]
        [Range(0f, 1f)] public float tableFriction = 0.25f;

        [Tooltip("Exaggerates how much spin changes the bounce: topspin kicking forward, backspin checking up. 0 = spin ignored, 1 = real.")]
        [Range(0f, 3f)] public float spinBounceEffect = 1f;

        [Header("Racket")]
        [Tooltip("Bounciness of the racket rubber.")]
        [Range(0.3f, 1.2f)] public float racketRestitution = 0.78f;

        [Tooltip("Grip of the racket rubber. Higher lets brushing strokes generate more spin.")]
        [Range(0f, 2f)] public float racketFriction = 1.1f;

        [Tooltip("Multiplier on the spin a racket contact produces.")]
        [Range(0f, 3f)] public float racketSpinScale = 1f;

        [Tooltip("Multiplier on ball speed leaving the racket.")]
        [Range(0.5f, 2f)] public float racketPowerScale = 1f;

        [Tooltip("How strongly a racket with an aim target steers the shot onto that target. 0 = pure physics, 1 = always lands on target.")]
        [Range(0f, 1f)] public float aimAssist = 0f;

        [Header("Net and floor")]
        [Range(0f, 1f)] public float netRestitution = 0.15f;
        [Range(0f, 1f)] public float netFriction = 0.6f;
        [Range(0f, 1f)] public float floorRestitution = 0.8f;
        [Range(0f, 1f)] public float floorFriction = 0.4f;

        [Header("Limits")]
        [Tooltip("Hard cap on ball speed in m/s. Hard smashes reach about 30.")]
        [Range(5f, 40f)] public float maxSpeed = 35f;

        [Tooltip("Hard cap on spin in rpm. Strong loops reach about 9000.")]
        [Range(500f, 12000f)] public float maxSpinRpm = 10000f;

        /// <summary>Physically grounded values.</summary>
        public static TableTennisTuning Realistic()
        {
            return new TableTennisTuning();
        }

        /// <summary>Slower, floatier, bigger spin effects, forgiving rackets.</summary>
        public static TableTennisTuning Arcade()
        {
            return new TableTennisTuning
            {
                gravityScale = 0.8f,
                dragScale = 0.45f,
                magnusScale = 2f,
                spinDecay = 0.05f,
                simulationSpeed = 0.8f,
                tableRestitution = 0.93f,
                tableFriction = 0.4f,
                spinBounceEffect = 1.8f,
                racketRestitution = 0.85f,
                racketFriction = 1.5f,
                racketSpinScale = 1.5f,
                racketPowerScale = 1f,
                aimAssist = 0.7f,
                netRestitution = 0.1f,
                netFriction = 0.6f,
                floorRestitution = 0.8f,
                floorFriction = 0.4f,
                maxSpeed = 16f,
                maxSpinRpm = 6000f,
            };
        }

        /// <summary>
        /// Starting point for room-scale VR on a Valve Index: real ball flight and bounce at
        /// 1:1 scale so it matches what your eyes and arm expect, with three allowances for
        /// playing with a weightless tracked controller instead of a real bat: slightly
        /// slower ball time, less power off the bat (controllers swing faster than a real
        /// bat can), and a light aim assist to make up for having no feel of the ball.
        /// </summary>
        public static TableTennisTuning ValveIndexVR()
        {
            return new TableTennisTuning
            {
                gravityScale = 1f,
                dragScale = 1f,
                magnusScale = 1.1f,
                spinDecay = 0.15f,
                simulationSpeed = 0.92f,
                tableRestitution = 0.88f,
                tableFriction = 0.25f,
                spinBounceEffect = 1f,
                racketRestitution = 0.72f,
                racketFriction = 1.1f,
                racketSpinScale = 0.9f,
                racketPowerScale = 0.85f,
                aimAssist = 0.15f,
                netRestitution = 0.15f,
                netFriction = 0.6f,
                floorRestitution = 0.8f,
                floorFriction = 0.4f,
                maxSpeed = 25f,
                maxSpinRpm = 8000f,
            };
        }

        /// <summary>Writes the blend of a and b into result (no allocation).</summary>
        public static void Lerp(TableTennisTuning a, TableTennisTuning b, float t, TableTennisTuning result)
        {
            t = Mathf.Clamp01(t);
            result.gravityScale = Mathf.Lerp(a.gravityScale, b.gravityScale, t);
            result.dragScale = Mathf.Lerp(a.dragScale, b.dragScale, t);
            result.magnusScale = Mathf.Lerp(a.magnusScale, b.magnusScale, t);
            result.spinDecay = Mathf.Lerp(a.spinDecay, b.spinDecay, t);
            result.simulationSpeed = Mathf.Lerp(a.simulationSpeed, b.simulationSpeed, t);
            result.tableRestitution = Mathf.Lerp(a.tableRestitution, b.tableRestitution, t);
            result.tableFriction = Mathf.Lerp(a.tableFriction, b.tableFriction, t);
            result.spinBounceEffect = Mathf.Lerp(a.spinBounceEffect, b.spinBounceEffect, t);
            result.racketRestitution = Mathf.Lerp(a.racketRestitution, b.racketRestitution, t);
            result.racketFriction = Mathf.Lerp(a.racketFriction, b.racketFriction, t);
            result.racketSpinScale = Mathf.Lerp(a.racketSpinScale, b.racketSpinScale, t);
            result.racketPowerScale = Mathf.Lerp(a.racketPowerScale, b.racketPowerScale, t);
            result.aimAssist = Mathf.Lerp(a.aimAssist, b.aimAssist, t);
            result.netRestitution = Mathf.Lerp(a.netRestitution, b.netRestitution, t);
            result.netFriction = Mathf.Lerp(a.netFriction, b.netFriction, t);
            result.floorRestitution = Mathf.Lerp(a.floorRestitution, b.floorRestitution, t);
            result.floorFriction = Mathf.Lerp(a.floorFriction, b.floorFriction, t);
            result.maxSpeed = Mathf.Lerp(a.maxSpeed, b.maxSpeed, t);
            result.maxSpinRpm = Mathf.Lerp(a.maxSpinRpm, b.maxSpinRpm, t);
        }
    }
}
