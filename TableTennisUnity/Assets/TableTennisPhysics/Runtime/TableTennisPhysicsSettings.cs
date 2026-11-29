using UnityEngine;

namespace TableTennisPhysics
{
    /// <summary>
    /// Shared physics settings. Create one with
    /// Assets > Create > Table Tennis > Physics Settings and assign it to the ball.
    /// Drag the Style slider to move from realistic to arcade; open either preset
    /// to fine tune the individual sliders at that end of the range.
    /// </summary>
    [CreateAssetMenu(menuName = "Table Tennis/Physics Settings", fileName = "TableTennisPhysicsSettings")]
    public class TableTennisPhysicsSettings : ScriptableObject
    {
        [Tooltip("0 = fully realistic, 1 = fully arcade. Everything in between is a blend of the two presets below.")]
        [Range(0f, 1f)] public float style = 0f;

        public TableTennisTuning realistic = TableTennisTuning.Realistic();
        public TableTennisTuning arcade = TableTennisTuning.Arcade();

        [Header("VR (Valve Index)")]
        [Tooltip("Use the VR preset below instead of the realistic/arcade blend.")]
        public bool vrProfile = false;
        public TableTennisTuning vr = TableTennisTuning.ValveIndexVR();
        [Tooltip("Headset refresh rate in Hz. The Index runs at 80, 90, 120 or 144. Physics is stepped once per headset frame so the ball never judders against head movement.")]
        [Range(72, 144)] public int vrRefreshRate = 120;

        [Header("Ball constants (regulation 40 mm ball)")]
        [Tooltip("Metres.")]
        [Range(0.01f, 0.05f)] public float ballRadius = 0.02f;
        [Tooltip("Kilograms.")]
        [Range(0.001f, 0.01f)] public float ballMass = 0.0027f;
        [Tooltip("kg/m3. Sea level at 20 C is 1.204.")]
        [Range(0.5f, 1.5f)] public float airDensity = 1.204f;
        [Range(0.1f, 1f)] public float dragCoefficient = 0.45f;

        [Header("Simulation")]
        [Tooltip("Physics steps per FixedUpdate. 4 at the default 50 Hz gives a 200 Hz simulation.")]
        [Range(1, 16)] public int substeps = 4;

        private readonly TableTennisTuning _current = new TableTennisTuning();

        /// <summary>The blended tuning for the current style value.</summary>
        public TableTennisTuning Current
        {
            get
            {
                if (vrProfile) TableTennisTuning.Lerp(vr, vr, 0f, _current);
                else TableTennisTuning.Lerp(realistic, arcade, style, _current);
                return _current;
            }
        }

        /// <summary>Drag and Magnus share this factor: 0.5 * rho * area / mass.</summary>
        public float AeroFactor
        {
            get { return 0.5f * airDensity * Mathf.PI * ballRadius * ballRadius / ballMass; }
        }

        [ContextMenu("Reset presets to defaults")]
        public void ResetPresets()
        {
            realistic = TableTennisTuning.Realistic();
            arcade = TableTennisTuning.Arcade();
            vr = TableTennisTuning.ValveIndexVR();
        }

        /// <summary>
        /// Call once at startup in a VR game (and again if the headset refresh rate changes):
        /// steps physics at the headset's frame rate.
        /// </summary>
        public void ApplyVrTiming()
        {
            Time.fixedDeltaTime = 1f / Mathf.Clamp(vrRefreshRate, 72, 144);
        }
    }
}
