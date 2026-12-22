using UnityEditor;
using UnityEngine;

namespace Fate.Systems.UIStyle.EditorTools
{
    /// <summary>
    /// Palette inspector: a swatch strip for a quick read of the whole palette, buttons to make it
    /// the default / offer it to players, and the generated theme shown read-only.
    /// </summary>
    [CustomEditor(typeof(UIPalette))]
    public sealed class UIPaletteEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var palette = (UIPalette)target;
            UIStyleSettings settings = UIPaletteGenerator.FindSettings();

            DrawSwatches(palette);
            EditorGUILayout.Space();

            if (settings == null)
            {
                EditorGUILayout.HelpBox("No UIStyleSettings asset found. Create one via Assets > Create > Fate > UI > Style Settings.", MessageType.Warning);
            }
            else
            {
                DrawSettingsControls(settings, palette);
            }

            EditorGUILayout.Space();

            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "theme");
            serializedObject.ApplyModifiedProperties();

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Generated Theme", palette.Theme, typeof(UnityEngine.UIElements.ThemeStyleSheet), false);
        }

        private static void DrawSettingsControls(UIStyleSettings settings, UIPalette palette)
        {
            bool isDefault = settings.activePalette == palette;
            bool isOffered = settings.palettes.Contains(palette);

            if (isDefault)
                EditorGUILayout.HelpBox("Default palette - edits restyle every screen immediately.", MessageType.Info);
            else
                EditorGUILayout.HelpBox("Edits apply live while this palette is the one showing (default in the editor, or picked in Settings > Interface in Play mode).", MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(isDefault))
                {
                    if (GUILayout.Button("Make Default Palette", GUILayout.Height(24)))
                    {
                        Undo.RecordObject(settings, "Set Default UI Palette");
                        settings.activePalette = palette;
                        if (!isOffered)
                            settings.palettes.Add(palette);
                        Save(settings);
                    }
                }

                if (GUILayout.Button(isOffered ? "Remove From Player Choices" : "Offer To Players", GUILayout.Height(24)))
                {
                    Undo.RecordObject(settings, "Change Player UI Palettes");
                    if (isOffered)
                        settings.palettes.Remove(palette);
                    else
                        settings.palettes.Add(palette);
                    Save(settings);
                }
            }
        }

        private static void Save(UIStyleSettings settings)
        {
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            UIPaletteGenerator.RegenerateAll();
        }

        private static void DrawSwatches(UIPalette palette)
        {
            Rect strip = GUILayoutUtility.GetRect(0, 28, GUILayout.ExpandWidth(true));
            int count = 0;
            foreach (var _ in palette.ColorRoles()) count++;

            float width = strip.width / count;
            int i = 0;
            foreach ((string name, Color color) in palette.ColorRoles())
            {
                var cell = new Rect(strip.x + i * width, strip.y, width, strip.height);
                EditorGUI.DrawRect(cell, color);
                GUI.Label(cell, new GUIContent(string.Empty, name));
                i++;
            }
        }
    }
}
