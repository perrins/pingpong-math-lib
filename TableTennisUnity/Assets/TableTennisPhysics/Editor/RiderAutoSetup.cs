using System.Collections.Generic;
using Unity.CodeEditor;
using UnityEditor;

namespace TableTennisPhysics.Editor
{
    /// <summary>
    /// Selects JetBrains Rider as Unity's script editor the first time this project is
    /// opened, so double-clicking a script (or Assets > Open C# Project) opens Rider.
    /// It only acts once per machine; change the editor any time in
    /// Edit > Preferences > External Tools.
    /// </summary>
    [InitializeOnLoad]
    internal static class RiderAutoSetup
    {
        private const string DoneKey = "TableTennisPhysics.RiderAutoSetup.Done";

        static RiderAutoSetup()
        {
            EditorApplication.delayCall += SelectRider;
        }

        private static void SelectRider()
        {
            if (EditorPrefs.GetBool(DoneKey, false)) return;

            string current = CodeEditor.CurrentEditorInstallation ?? "";
            if (current.ToLowerInvariant().Contains("rider"))
            {
                EditorPrefs.SetBool(DoneKey, true);
                return;
            }

            Dictionary<string, string> found = CodeEditor.Editor.GetFoundScriptEditorPaths();
            foreach (KeyValuePair<string, string> editor in found)
            {
                // Key is the install path, value is the display name.
                if (!editor.Value.ToLowerInvariant().Contains("rider") &&
                    !editor.Key.ToLowerInvariant().Contains("rider")) continue;

                CodeEditor.SetExternalScriptEditor(editor.Key);
                EditorPrefs.SetBool(DoneKey, true);
                UnityEngine.Debug.Log("Table Tennis Physics: set the script editor to " + editor.Value);
                return;
            }
        }
    }
}
