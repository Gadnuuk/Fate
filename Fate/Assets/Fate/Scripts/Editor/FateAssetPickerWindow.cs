using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// Small utility window listing several config assets of one type; clicking one opens it.
    /// Used by <see cref="FateConfigMenu"/> instead of a GenericMenu, because GenericMenu.ShowAsContext
    /// silently does nothing when called from a menu item (there is no current GUI event).
    /// </summary>
    public class FateAssetPickerWindow : EditorWindow
    {
        private List<Object> _assets = new();
        private Action<Object> _open;
        private Vector2 _scroll;

        public static void Open(string title, List<Object> assets, Action<Object> open)
        {
            var window = CreateInstance<FateAssetPickerWindow>();
            window.titleContent = new GUIContent($"Fate: {title}");
            window._assets = assets;
            window._open = open;

            float height = Mathf.Min(80f + assets.Count * 22f, 500f);
            Rect main = EditorGUIUtility.GetMainWindowPosition();
            window.position = new Rect(main.center.x - 180f, main.center.y - height / 2f, 360f, height);
            window.ShowUtility();
        }

        private void OnGUI()
        {
            // Lost across a domain reload - nothing sensible to show, so just close.
            if (_open == null)
            {
                Close();
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (Object asset in _assets)
            {
                if (asset == null)
                    continue;

                if (GUILayout.Button(new GUIContent(asset.name, AssetDatabase.GetAssetPath(asset)), EditorStyles.miniButton))
                {
                    _open(asset);
                    Close();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            if (GUILayout.Button($"Open All ({_assets.Count})"))
            {
                foreach (Object asset in _assets)
                    if (asset != null)
                        _open(asset);
                Close();
                GUIUtility.ExitGUI();
            }
        }
    }
}
