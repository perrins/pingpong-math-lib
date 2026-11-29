using System.Reflection;
using UnityEngine;

namespace TableTennisPhysics
{
    /// <summary>
    /// In-game slider panel for tuning the physics while playing. Add it to any
    /// GameObject and assign the same settings asset the ball uses.
    /// Note: in the editor, changes made to a settings asset during Play mode are kept.
    /// </summary>
    public class TableTennisTuningPanel : MonoBehaviour
    {
        public TableTennisPhysicsSettings settings;
        public bool open = true;
        public Vector2 screenPosition = new Vector2(10f, 10f);
        public float width = 380f;

        private static readonly FieldInfo[] Fields =
            typeof(TableTennisTuning).GetFields(BindingFlags.Public | BindingFlags.Instance);
        private static readonly string[] PresetNames = { "Edit Realistic", "Edit Arcade", "Edit VR" };

        private int _preset;
        private Vector2 _scroll;

        [Tooltip("Turn off to embed the sliders in your own OnGUI by calling DrawContents().")]
        public bool drawWindow = true;

        private void OnGUI()
        {
            if (settings == null || !drawWindow) return;

            float height = open ? Mathf.Min(Screen.height - screenPosition.y - 10f, 720f) : 60f;
            GUILayout.BeginArea(new Rect(screenPosition.x, screenPosition.y, width, height), GUI.skin.box);

            if (GUILayout.Button(open ? "Table Tennis Physics  (hide)" : "Table Tennis Physics  (show)"))
                open = !open;

            if (open)
            {
                _scroll = GUILayout.BeginScrollView(_scroll);
                DrawContents();
                GUILayout.EndScrollView();
            }

            GUILayout.EndArea();
        }

        /// <summary>Draws the style slider and every tuning slider with GUILayout. Call from OnGUI.</summary>
        public void DrawContents()
        {
            if (settings == null) return;

            bool vr = GUILayout.Toggle(settings.vrProfile, " Use the Valve Index VR preset");
            if (vr != settings.vrProfile)
            {
                settings.vrProfile = vr;
                _preset = vr ? 2 : 0;
            }
            if (settings.vrProfile)
            {
                GUILayout.Label("Style slider is not used while the VR preset is on.");
            }
            else
            {
                GUILayout.Label("Style:  Realistic  <  " + settings.style.ToString("0.00") + "  >  Arcade");
                settings.style = GUILayout.HorizontalSlider(settings.style, 0f, 1f);
            }
            GUILayout.Space(6f);

            _preset = GUILayout.Toolbar(_preset, PresetNames);
            TableTennisTuning preset = _preset == 0 ? settings.realistic : _preset == 1 ? settings.arcade : settings.vr;
            TableTennisTuning blended = settings.Current;

            for (int i = 0; i < Fields.Length; i++)
            {
                FieldInfo field = Fields[i];
                if (field.FieldType != typeof(float)) continue;
                RangeAttribute range = field.GetCustomAttribute<RangeAttribute>();
                if (range == null) continue;

                float value = (float)field.GetValue(preset);
                float inUse = (float)field.GetValue(blended);
                GUILayout.Label(field.Name + ":  " + value.ToString("0.###") +
                                "    (in use: " + inUse.ToString("0.###") + ")");
                float changed = GUILayout.HorizontalSlider(value, range.min, range.max);
                if (changed != value) field.SetValue(preset, changed);
            }

            if (GUILayout.Button("Reset all presets to defaults"))
                settings.ResetPresets();
        }
    }
}
