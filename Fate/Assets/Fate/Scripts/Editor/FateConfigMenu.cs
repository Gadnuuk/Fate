using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Boot;
using Fate.Systems.Content;
using Fate.Systems.Game;
using Fate.Systems.InputActions;
using Fate.Systems.UIStyle;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Top-level "Fate" menu that opens each project config asset in a floating inspector
    /// (Properties) window, so developers don't have to hunt through Resources folders.
    ///
    /// Assets are located by type, so renaming/moving them doesn't break the menu. When a type has
    /// several assets (e.g. input actions), a <see cref="FateAssetPickerWindow"/> lists them.
    /// </summary>
    public static class FateConfigMenu
    {
        private const string Root = "Fate/";

        // Priorities: gaps of 11+ between groups make Unity draw a separator.
        [MenuItem(Root + "Boot Sequence", priority = 0)]
        private static void OpenBootSequence() => Open<BootSequence>("Boot Sequence");

        [MenuItem(Root + "Content Catalog", priority = 20)]
        private static void OpenContentCatalog() => Open<ContentCatalog>("Content Catalog");

        [MenuItem(Root + "Input/Input Config", priority = 40)]
        private static void OpenInputConfig() => Open<InputConfig>("Input Config");

        [MenuItem(Root + "Input/Input Contexts", priority = 41)]
        private static void OpenInputContexts() => Open<InputContext>("Input Contexts");

        [MenuItem(Root + "Input/Input Actions", priority = 42)]
        private static void OpenInputActions() => Open<InputAction>("Input Actions");

        [MenuItem(Root + "Split Screen Layouts", priority = 60)]
        private static void OpenSplitScreenLayouts() => Open<SplitScreenLayoutSet>("Split Screen Layouts");

        [MenuItem(Root + "UI Style/Style Settings", priority = 80)]
        private static void OpenUIStyleSettings() => Open<UIStyleSettings>("UI Style Settings");

        [MenuItem(Root + "UI Style/Default Palette", priority = 81)]
        private static void OpenActivePalette()
        {
            UIPalette active = FindAssets<UIStyleSettings>().FirstOrDefault()?.activePalette;
            if (active != null)
                Show(active);
            else
                Open<UIPalette>("UI Palettes");
        }

        [MenuItem(Root + "UI Style/All Palettes", priority = 82)]
        private static void OpenPalettes() => Open<UIPalette>("UI Palettes");

        private static void Open<T>(string label) where T : ScriptableObject
        {
            List<T> assets = FindAssets<T>();

            if (assets.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    $"Fate: {label}",
                    $"No {typeof(T).Name} asset exists in the project.\n\nCreate one via Assets > Create > Fate.",
                    "OK");
                return;
            }

            if (assets.Count == 1)
            {
                Show(assets[0]);
                return;
            }

            FateAssetPickerWindow.Open(label, assets.Cast<Object>().ToList(), Show);
        }

        private static List<T> FindAssets<T>() where T : ScriptableObject
        {
            return AssetDatabase.FindAssets($"t:{typeof(T).Name}")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<T>)
                .Where(asset => asset != null) // t: filter matches by name, so drop same-named types from other namespaces
                .OrderBy(asset => AssetDatabase.GetAssetPath(asset))
                .ToList();
        }

        internal static void Show(Object asset)
        {
            EditorGUIUtility.PingObject(asset);
            EditorUtility.OpenPropertyEditor(asset);
        }
    }
}
