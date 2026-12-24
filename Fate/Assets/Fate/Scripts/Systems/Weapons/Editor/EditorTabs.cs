using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Tab rows for the Fate tool windows, styled per level so they don't blend together:
    /// <list type="bullet">
    /// <item><see cref="Main"/> - tall, bold buttons across the top.</item>
    /// <item><see cref="Sub"/> - flat text tabs on a faint strip, the picked one bold with an accent underline.</item>
    /// <item><see cref="Choice"/> - a labeled row of small buttons, for picking a kind inside a view.</item>
    /// </list>
    /// </summary>
    internal static class EditorTabs
    {
        private const float MainHeight = 26f;
        private const float SubHeight = 22f;

        private static GUIStyle s_main, s_subOn, s_subOff;

        private static Color Accent => EditorGUIUtility.isProSkin ? new Color(0.35f, 0.62f, 1f) : new Color(0.1f, 0.4f, 0.85f);
        private static Color Strip => EditorGUIUtility.isProSkin ? new Color(0f, 0f, 0f, 0.18f) : new Color(0f, 0f, 0f, 0.06f);
        private static Color Line => EditorGUIUtility.isProSkin ? new Color(0f, 0f, 0f, 0.35f) : new Color(0f, 0f, 0f, 0.15f);

        private static void EnsureStyles()
        {
            if (s_main != null)
                return;

            s_main = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fixedHeight = MainHeight, fontSize = 12 };

            s_subOff = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 2) };
            Color dim = EditorGUIUtility.isProSkin ? new Color(0.62f, 0.62f, 0.62f) : new Color(0.38f, 0.38f, 0.38f);
            s_subOff.normal.textColor = dim;
            s_subOff.hover.textColor = EditorStyles.label.normal.textColor;

            s_subOn = new GUIStyle(s_subOff) { fontStyle = FontStyle.Bold };
            s_subOn.normal.textColor = EditorStyles.label.normal.textColor;
            s_subOn.hover.textColor = EditorStyles.label.normal.textColor;
        }

        /// <summary>Top-level tabs: tall, bold buttons.</summary>
        public static int Main(int selected, string[] names)
        {
            EnsureStyles();
            int picked = GUILayout.Toolbar(selected, names, s_main, GUILayout.Height(MainHeight));
            EditorGUILayout.Space(2f);
            return picked;
        }

        /// <summary>Second-level tabs under a main tab: flat text tabs, the picked one underlined.</summary>
        public static int Sub(int selected, string[] names)
        {
            EnsureStyles();
            Rect row = GUILayoutUtility.GetRect(0f, SubHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(row, Strip);
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), Line);
            }

            float x = row.x + 6f;
            for (int i = 0; i < names.Length; i++)
            {
                var content = new GUIContent(names[i]);
                GUIStyle style = i == selected ? s_subOn : s_subOff;
                float width = Mathf.Max(56f, s_subOn.CalcSize(content).x + 20f);
                var tab = new Rect(x, row.y, width, row.height);
                EditorGUIUtility.AddCursorRect(tab, MouseCursor.Link);

                if (GUI.Button(tab, content, style) && i != selected)
                {
                    selected = i;
                    GUIUtility.keyboardControl = 0;
                }

                if (i == selected && Event.current.type == EventType.Repaint)
                    EditorGUI.DrawRect(new Rect(tab.x + 4f, tab.yMax - 3f, tab.width - 8f, 2f), Accent);
                x += width;
            }

            EditorGUILayout.Space(4f);
            return selected;
        }

        /// <summary>A labeled row of small buttons for picking a kind within a view (not a tab level).</summary>
        public static int Choice(string label, int selected, string[] names)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                selected = GUILayout.Toolbar(selected, names, EditorStyles.miniButton);
            }

            EditorGUILayout.Space(2f);
            return selected;
        }
    }
}
