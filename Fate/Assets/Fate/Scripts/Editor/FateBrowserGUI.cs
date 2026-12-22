using System;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Shared look for Fate's list-style browser windows (<see cref="FatePawnBrowserWindow"/>,
    /// <see cref="FateContentBrowserWindow"/>): a search toolbar, a summary line, and one boxed row
    /// per item with an icon, title, path, optional warning, and a column of action buttons.
    /// </summary>
    public static class FateBrowserGUI
    {
        public const float RowHeight = 56f;

        private static readonly Color WarningColor = new(1f, 0.6f, 0.3f);

        /// <summary>Search field followed by any extra toolbar controls drawn by <paramref name="drawExtras"/>.</summary>
        public static string Toolbar(string search, Action drawExtras)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                search = GUILayout.TextField(search ?? string.Empty, EditorStyles.toolbarSearchField, GUILayout.ExpandWidth(true));
                drawExtras?.Invoke();
            }

            return search;
        }

        public static bool ToolbarButton(string label, float width) =>
            GUILayout.Button(label, EditorStyles.toolbarButton, GUILayout.Width(width));

        public static void Summary(string text) => EditorGUILayout.LabelField(text, EditorStyles.miniLabel);

        /// <summary>True when <paramref name="search"/> is empty or found (case-insensitively) in any of <paramref name="fields"/>.</summary>
        public static bool Matches(string search, params string[] fields)
        {
            if (string.IsNullOrEmpty(search))
                return true;

            foreach (string field in fields)
            {
                if (field != null && field.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// One boxed row. <paramref name="detail"/> is an optional extra muted line under the path;
        /// <paramref name="warning"/> (if any) is drawn in orange beneath that. <paramref name="drawButtons"/>
        /// draws the right-hand button column.
        /// </summary>
        public static void Row(Texture icon, string title, string path, string detail, string warning, Action drawButtons)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox, GUILayout.MinHeight(RowHeight)))
            {
                GUILayout.Label(icon, GUILayout.Width(RowHeight - 8f), GUILayout.Height(RowHeight - 8f));

                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(new GUIContent(path, path), EditorStyles.miniLabel);

                    if (!string.IsNullOrEmpty(detail))
                        EditorGUILayout.LabelField(detail, EditorStyles.miniLabel);

                    if (!string.IsNullOrEmpty(warning))
                    {
                        Color previous = GUI.contentColor;
                        GUI.contentColor = WarningColor;
                        EditorGUILayout.LabelField(warning, EditorStyles.miniLabel);
                        GUI.contentColor = previous;
                    }
                }

                using (new EditorGUILayout.VerticalScope(GUILayout.Width(70f)))
                    drawButtons?.Invoke();
            }
        }

        /// <summary>Selects <paramref name="asset"/> and pings it in the Project window.</summary>
        public static void SelectAndPing(UnityEngine.Object asset)
        {
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }
    }
}
