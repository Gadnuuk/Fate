using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Game;
using FishNet.Object;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Fate > Pawns. Lists every prefab under any <c>Resources/Pawns</c> folder - the same set
    /// <see cref="PawnCatalog"/> loads at runtime - so pawns can be browsed and opened for editing
    /// without digging through the Project window.
    ///
    /// Each row shows the pawn's friendly <see cref="Pawn.DisplayName"/> (what players see) and an
    /// Enable/Disable button for <see cref="Pawn.ListedInCatalog"/>. Prefabs the lobby won't offer
    /// (disabled, missing <see cref="NetworkObject"/> or <see cref="PawnNetworkBridge"/>, or a name
    /// another pawn already uses) are still listed, with the reason, so it's obvious why a pawn
    /// isn't showing up in game.
    /// </summary>
    public class FatePawnBrowserWindow : EditorWindow
    {
        private const string PawnFolderMarker = "/Resources/" + PawnCatalog.ResourcesFolder + "/";

        private class PawnRow
        {
            public GameObject Prefab;
            public Pawn Pawn; // null if the prefab has no Pawn component
            public string Path;
            public string DisplayName;
            public bool HasCustomName;
            public bool Listed;
            public string Problem; // null = spawnable; can show in the lobby when Listed
        }

        private readonly List<PawnRow> _rows = new();
        private Vector2 _scroll;
        private string _search = string.Empty;
        private bool _needsRefresh = true;

        [MenuItem("Fate/Pawns", priority = 30)]
        private static void Open()
        {
            var window = GetWindow<FatePawnBrowserWindow>();
            window.titleContent = new GUIContent("Fate: Pawns", EditorGUIUtility.IconContent("Prefab Icon").image);
            window.minSize = new Vector2(360f, 200f);
            window.Show();
        }

        // Pick up prefabs added, removed, renamed or edited (e.g. a NetworkObject added) while open.
        private void OnProjectChange() => _needsRefresh = true;

        private void OnFocus() => _needsRefresh = true;

        private void Refresh()
        {
            _needsRefresh = false;
            _rows.Clear();

            var seenNames = new HashSet<string>();

            IEnumerable<string> paths = AssetDatabase.FindAssets("t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.Replace('\\', '/').Contains(PawnFolderMarker))
                .OrderBy(path => path);

            foreach (string path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                var pawn = prefab.GetComponent<Pawn>();
                bool listed = pawn == null || pawn.ListedInCatalog;

                // Same checks, in the same order, as PawnCatalog - unlisted pawns are skipped there
                // before the duplicate-name check, so they don't claim a name here either.
                string problem = null;
                if (prefab.GetComponent<NetworkObject>() == null)
                    problem = "No NetworkObject - can't be spawned";
                else if (prefab.GetComponent<PawnNetworkBridge>() == null)
                    problem = $"No {nameof(PawnNetworkBridge)} - can't be spawned";
                else if (listed && !seenNames.Add(prefab.name))
                    problem = "Duplicate prefab name - ignored by PawnCatalog";

                _rows.Add(new PawnRow
                {
                    Prefab = prefab,
                    Pawn = pawn,
                    Path = path,
                    DisplayName = PawnCatalog.GetDisplayName(pawn, prefab.name),
                    HasCustomName = pawn != null && !string.IsNullOrWhiteSpace(pawn.DisplayName),
                    Listed = listed,
                    Problem = problem,
                });
            }

            // In the lobby first (matching its order), then disabled pawns, then unspawnable prefabs.
            _rows.Sort((a, b) =>
            {
                int byGroup = SortGroup(a).CompareTo(SortGroup(b));
                return byGroup != 0 ? byGroup : string.CompareOrdinal(a.DisplayName, b.DisplayName);
            });
        }

        private static int SortGroup(PawnRow row) => row.Problem != null ? 2 : row.Listed ? 0 : 1;

        private void OnGUI()
        {
            if (_needsRefresh)
                Refresh();

            _search = FateBrowserGUI.Toolbar(_search, () =>
            {
                if (FateBrowserGUI.ToolbarButton("Refresh", 60f))
                    Refresh();

                if (FateBrowserGUI.ToolbarButton("Show Folder", 80f))
                    PingPawnFolder();
            });

            int inLobby = _rows.Count(r => r.Problem == null && r.Listed);
            int disabled = _rows.Count(r => r.Problem == null && !r.Listed);
            int broken = _rows.Count(r => r.Problem != null);
            FateBrowserGUI.Summary($"{inLobby} in the lobby, {disabled} disabled, {broken} not spawnable");

            if (_rows.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    $"No prefabs found under a Resources/{PawnCatalog.ResourcesFolder} folder.",
                    MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (PawnRow row in _rows)
            {
                if (row.Prefab == null)
                {
                    _needsRefresh = true; // deleted since the last refresh
                    continue;
                }

                if (FateBrowserGUI.Matches(_search, row.DisplayName, row.Prefab.name, row.Path))
                    DrawRow(row);
            }
            EditorGUILayout.EndScrollView();

            // Previews load asynchronously - keep repainting until they arrive.
            if (AssetPreview.IsLoadingAssetPreviews())
                Repaint();
        }

        private void DrawRow(PawnRow row)
        {
            Texture preview = AssetPreview.GetAssetPreview(row.Prefab) ?? AssetPreview.GetMiniThumbnail(row.Prefab);

            string detail = row.HasCustomName
                ? $"Prefab: {row.Prefab.name}"
                : $"Prefab: {row.Prefab.name}  ·  no display name set";

            string warning = row.Problem ?? (row.Listed ? null : "Disabled - hidden from the lobby");

            FateBrowserGUI.Row(preview, row.DisplayName, row.Path, detail, warning, () =>
            {
                using (new EditorGUI.DisabledScope(row.Pawn == null))
                {
                    var toggleContent = row.Listed
                        ? new GUIContent("Disable", "Hide this pawn from the lobby's pawn picker.")
                        : new GUIContent("Enable", "Offer this pawn in the lobby's pawn picker.");

                    if (GUILayout.Button(toggleContent))
                    {
                        SetListed(row.Prefab, !row.Listed);
                        Refresh();
                        GUIUtility.ExitGUI();
                    }
                }

                if (GUILayout.Button("Edit"))
                {
                    AssetDatabase.OpenAsset(row.Prefab); // opens Prefab Mode
                    GUIUtility.ExitGUI();
                }

                if (GUILayout.Button("Select"))
                    FateBrowserGUI.SelectAndPing(row.Prefab);
            });
        }

        /// <summary>Writes <see cref="Pawn"/>'s listedInCatalog on the prefab asset itself (an override, for a variant) and saves it, with undo.</summary>
        private static void SetListed(GameObject prefab, bool listed)
        {
            var pawn = prefab.GetComponent<Pawn>();
            if (pawn == null)
                return;

            var serialized = new SerializedObject(pawn);
            serialized.FindProperty("listedInCatalog").boolValue = listed;
            serialized.ApplyModifiedProperties(); // records undo

            PrefabUtility.SavePrefabAsset(prefab);
        }

        private static void PingPawnFolder()
        {
            string folder = AssetDatabase.FindAssets(PawnCatalog.ResourcesFolder + " t:Folder")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(path => (path + "/").Contains(PawnFolderMarker));

            if (folder == null)
                return;

            FateBrowserGUI.SelectAndPing(AssetDatabase.LoadAssetAtPath<Object>(folder));
        }
    }
}
