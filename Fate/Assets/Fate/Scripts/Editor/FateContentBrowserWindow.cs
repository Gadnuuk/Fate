using System.Collections.Generic;
using System.Linq;
using System.IO;
using Fate.Systems.Boot;
using Fate.Systems.Content;
using Fate.Systems.Utilities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fate.EditorTools
{
    /// <summary>
    /// Fate > Content Catalog. Lists every <see cref="ContentBundle"/> in the project - the
    /// <see cref="ContentCatalog"/>'s playable bundles first, in catalog order, then everything else
    /// (frontend bundles like the main menu and lobby) - and opens a bundle's scenes in the editor
    /// the way <see cref="ContentSceneManager"/> loads them at runtime: base scene first (and made
    /// active, so new objects land there), then each layer additively.
    ///
    /// Open replaces the current scene setup (after offering to save changes); Add layers the
    /// bundle on top of whatever is already open. Streaming scenes can optionally be added to the
    /// hierarchy unloaded, ready to be loaded individually. "+ Catalog" / "- Catalog" add a bundle
    /// to (the end of) or remove it from the catalog, i.e. whether the lobby offers it.
    ///
    /// The toolbar's Open Boot button opens the boot scene (the one holding the
    /// <see cref="BootSequenceManager"/>), i.e. where Play should start from to run the real game flow.
    /// </summary>
    public class FateContentBrowserWindow : EditorWindow
    {
        private const string IncludeStreamingPrefKey = "Fate.ContentBrowser.IncludeStreaming";

        private class BundleRow
        {
            public ContentBundle Bundle;
            public string Path;
            public int CatalogIndex; // -1 = not in the catalog
            public string Detail;
            public string Problem; // null = every scene is assigned and exists
        }

        private readonly List<BundleRow> _rows = new();
        private ContentCatalog _catalog;
        private Vector2 _scroll;
        private string _search = string.Empty;
        private bool _needsRefresh = true;
        private bool _includeStreaming;
        private string _bootScenePath; // null until looked up; empty if none was found

        [MenuItem("Fate/Content Catalog", priority = 20)]
        private static void Open()
        {
            var window = GetWindow<FateContentBrowserWindow>();
            window.titleContent = new GUIContent("Fate: Content", EditorGUIUtility.IconContent("SceneAsset Icon").image);
            window.minSize = new Vector2(400f, 200f);
            window.Show();
        }

        private void OnEnable()
        {
            _includeStreaming = EditorPrefs.GetBool(IncludeStreamingPrefKey, false);
            EditorSceneManager.sceneOpened += OnSceneSetupChanged;
            EditorSceneManager.sceneClosed += OnSceneClosed;
        }

        private void OnDisable()
        {
            EditorSceneManager.sceneOpened -= OnSceneSetupChanged;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
        }

        // Keep the "Open" markers in sync with the hierarchy.
        private void OnSceneSetupChanged(Scene scene, OpenSceneMode mode) => Repaint();

        private void OnSceneClosed(Scene scene) => Repaint();

        private void OnProjectChange()
        {
            _needsRefresh = true;
            _bootScenePath = null; // scenes may have moved/changed - look the boot scene up again
        }

        private void OnFocus() => _needsRefresh = true;

        private void Refresh()
        {
            _needsRefresh = false;
            _rows.Clear();
            // Scanning scene files is the slow part, so only redo it after a project change.
            if (_bootScenePath == null || (_bootScenePath.Length > 0 && !File.Exists(_bootScenePath)))
                _bootScenePath = FindBootScenePath();

            string[] catalogGuids = AssetDatabase.FindAssets($"t:{nameof(ContentCatalog)}");
            _catalog = catalogGuids
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<ContentCatalog>)
                .FirstOrDefault(c => c != null);

            List<ContentBundle> catalogOrder = _catalog != null
                ? _catalog.PlayableBundles.Where(b => b != null).ToList()
                : new List<ContentBundle>();

            IEnumerable<ContentBundle> bundles = AssetDatabase.FindAssets($"t:{nameof(ContentBundle)}")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<ContentBundle>)
                .Where(b => b != null);

            foreach (ContentBundle bundle in bundles)
            {
                _rows.Add(new BundleRow
                {
                    Bundle = bundle,
                    Path = AssetDatabase.GetAssetPath(bundle),
                    CatalogIndex = catalogOrder.IndexOf(bundle),
                    Detail = DescribeScenes(bundle),
                    Problem = FindProblem(bundle),
                });
            }

            // Catalog bundles in catalog (lobby) order, then the rest alphabetically.
            _rows.Sort((a, b) =>
            {
                bool aIn = a.CatalogIndex >= 0, bIn = b.CatalogIndex >= 0;
                if (aIn != bIn)
                    return aIn ? -1 : 1;
                return aIn
                    ? a.CatalogIndex.CompareTo(b.CatalogIndex)
                    : string.CompareOrdinal(a.Bundle.name, b.Bundle.name);
            });
        }

        private void OnGUI()
        {
            if (_needsRefresh)
                Refresh();

            _search = FateBrowserGUI.Toolbar(_search, () =>
            {
                bool include = GUILayout.Toggle(_includeStreaming,
                    new GUIContent("Streaming", "Also add the bundle's streaming scenes to the hierarchy, unloaded."),
                    EditorStyles.toolbarButton, GUILayout.Width(70f));
                if (include != _includeStreaming)
                {
                    _includeStreaming = include;
                    EditorPrefs.SetBool(IncludeStreamingPrefKey, include);
                }

                if (FateBrowserGUI.ToolbarButton("Refresh", 60f))
                    Refresh();

                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_bootScenePath) || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    var bootContent = new GUIContent("Open Boot", string.IsNullOrEmpty(_bootScenePath)
                        ? $"No scene containing a {nameof(BootSequenceManager)} was found."
                        : $"Replace the open scenes with {_bootScenePath}.");

                    if (GUILayout.Button(bootContent, EditorStyles.toolbarButton, GUILayout.Width(75f)))
                    {
                        OpenBootScene();
                        GUIUtility.ExitGUI();
                    }
                }

                using (new EditorGUI.DisabledScope(_catalog == null))
                {
                    if (FateBrowserGUI.ToolbarButton("Edit Catalog", 80f))
                        FateConfigMenu.Show(_catalog);
                }
            });

            int inCatalog = _rows.Count(r => r.CatalogIndex >= 0);
            FateBrowserGUI.Summary(_catalog == null
                ? $"No {nameof(ContentCatalog)} asset - {_rows.Count} bundle(s), none playable"
                : $"{inCatalog} playable (in {_catalog.name}), {_rows.Count - inCatalog} other");

            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("Exit Play Mode to open bundles in the editor.", MessageType.Info);

            if (_rows.Count == 0)
            {
                EditorGUILayout.HelpBox($"No {nameof(ContentBundle)} assets in the project.", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            bool drewOtherHeader = false;
            foreach (BundleRow row in _rows)
            {
                if (row.Bundle == null)
                {
                    _needsRefresh = true; // deleted since the last refresh
                    continue;
                }

                if (!FateBrowserGUI.Matches(_search, row.Bundle.name, row.Path))
                    continue;

                if (row.CatalogIndex < 0 && !drewOtherHeader && inCatalog > 0)
                {
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("Not in catalog", EditorStyles.miniBoldLabel);
                    drewOtherHeader = true;
                }

                DrawRow(row);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawRow(BundleRow row)
        {
            string title = row.Bundle.name;
            if (IsOpen(row.Bundle))
                title += "  (open)";

            Texture icon = EditorGUIUtility.IconContent("SceneAsset Icon").image;

            FateBrowserGUI.Row(icon, title, row.Path, row.Detail, row.Problem, () =>
            {
                using (new EditorGUI.DisabledScope(row.Problem != null || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(new GUIContent("Open", "Replace the open scenes with this bundle.")))
                    {
                        OpenBundle(row.Bundle, additive: false);
                        GUIUtility.ExitGUI();
                    }

                    if (GUILayout.Button(new GUIContent("Add", "Open this bundle's scenes alongside the ones already open.")))
                    {
                        OpenBundle(row.Bundle, additive: true);
                        GUIUtility.ExitGUI();
                    }
                }

                using (new EditorGUI.DisabledScope(_catalog == null))
                {
                    bool inCatalog = row.CatalogIndex >= 0;
                    var catalogContent = inCatalog
                        ? new GUIContent("- Catalog", "Remove this bundle from the catalog - it will no longer be selectable in the lobby.")
                        : new GUIContent("+ Catalog", "Add this bundle to the end of the catalog, making it selectable in the lobby.");

                    if (GUILayout.Button(catalogContent))
                    {
                        SetInCatalog(row.Bundle, !inCatalog);
                        Refresh();
                        GUIUtility.ExitGUI();
                    }
                }

                if (GUILayout.Button("Select"))
                    FateBrowserGUI.SelectAndPing(row.Bundle);
            });
        }

        /// <summary>
        /// Adds <paramref name="bundle"/> to the end of the catalog's playable bundles, or removes
        /// every entry for it. Goes through SerializedObject so it's undoable, then saves the asset.
        /// </summary>
        private void SetInCatalog(ContentBundle bundle, bool include)
        {
            if (_catalog == null)
                return;

            var serialized = new SerializedObject(_catalog);
            SerializedProperty list = serialized.FindProperty("playableBundles");

            if (include)
            {
                int index = list.arraySize;
                list.InsertArrayElementAtIndex(index);
                list.GetArrayElementAtIndex(index).objectReferenceValue = bundle;
            }
            else
            {
                for (int i = list.arraySize - 1; i >= 0; i--)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == bundle)
                    {
                        // Clearing first, so the delete removes the slot rather than just nulling it (old Unity behaviour).
                        list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                        list.DeleteArrayElementAtIndex(i);
                    }
                }
            }

            serialized.ApplyModifiedProperties(); // records undo
            AssetDatabase.SaveAssetIfDirty(_catalog);
        }

        private void OpenBundle(ContentBundle bundle, bool additive)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return; // user cancelled

            Scene baseScene = EditorSceneManager.OpenScene(bundle.BaseScene.ScenePath,
                additive ? OpenSceneMode.Additive : OpenSceneMode.Single);

            if (!additive)
                SceneManager.SetActiveScene(baseScene); // matches ContentSceneManager - new objects go into the base scene

            foreach (SceneReference layer in bundle.Layers)
            {
                if (layer != null && layer.IsAssigned)
                    EditorSceneManager.OpenScene(layer.ScenePath, OpenSceneMode.Additive);
            }

            if (_includeStreaming)
            {
                foreach (SceneReference streaming in bundle.StreamingScenes)
                {
                    if (streaming != null && streaming.IsAssigned && !SceneManager.GetSceneByPath(streaming.ScenePath).IsValid())
                        EditorSceneManager.OpenScene(streaming.ScenePath, OpenSceneMode.AdditiveWithoutLoading);
                }
            }

            Repaint();
        }

        private void OpenBootScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return; // user cancelled

            EditorSceneManager.OpenScene(_bootScenePath, OpenSceneMode.Single);
            Repaint();
        }

        /// <summary>
        /// The boot scene is whichever project scene holds the <see cref="BootSequenceManager"/>,
        /// found by scanning scene files (text-serialized YAML) for that script's GUID - so it keeps
        /// working if the scene is renamed or moved. Returns empty if none (or the script) is found.
        /// </summary>
        private static string FindBootScenePath()
        {
            MonoScript script = AssetDatabase.FindAssets($"t:MonoScript {nameof(BootSequenceManager)}")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<MonoScript>)
                .FirstOrDefault(s => s != null && s.GetClass() == typeof(BootSequenceManager));

            if (script == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(script, out string scriptGuid, out long _))
                return string.Empty;

            string needle = "guid: " + scriptGuid;

            return AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !path.StartsWith("Assets/FishNet/")) // skip third-party demo scenes
                .OrderBy(path => path)
                .FirstOrDefault(path => File.Exists(path) && File.ReadAllText(path).Contains(needle))
                ?? string.Empty;
        }

        private static bool IsOpen(ContentBundle bundle) =>
            bundle.BaseScene != null && bundle.BaseScene.IsAssigned &&
            SceneManager.GetSceneByPath(bundle.BaseScene.ScenePath).isLoaded;

        private static string DescribeScenes(ContentBundle bundle)
        {
            int layers = bundle.Layers.Count(l => l != null && l.IsAssigned);
            int streaming = bundle.StreamingScenes.Count(s => s != null && s.IsAssigned);

            string baseName = bundle.BaseScene != null && bundle.BaseScene.IsAssigned ? bundle.BaseScene.SceneName : "(none)";
            string detail = $"Base: {baseName}  +{layers} layer(s)";
            if (streaming > 0)
                detail += $", {streaming} streaming";
            if (bundle.GameModePrefab != null)
                detail += $"  ·  {bundle.GameModePrefab.name}";
            return detail;
        }

        // Only base + layers block opening - streaming scenes are optional extras.
        private static string FindProblem(ContentBundle bundle)
        {
            if (bundle.BaseScene == null || !bundle.BaseScene.IsAssigned)
                return "No base scene assigned";

            if (!SceneExists(bundle.BaseScene))
                return $"Base scene missing: {bundle.BaseScene.ScenePath}";

            SceneReference missingLayer = bundle.Layers.FirstOrDefault(l => l != null && l.IsAssigned && !SceneExists(l));
            if (missingLayer != null)
                return $"Layer scene missing: {missingLayer.ScenePath}";

            return null;
        }

        private static bool SceneExists(SceneReference scene) =>
            AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.ScenePath) != null;
    }
}
