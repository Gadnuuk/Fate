using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// Makes new guns and edits them, without needing to know how the pieces fit together.
    ///
    /// Create tab: wraps a mesh (a model file or prefab) in a weapon prefab with a
    /// <see cref="WeaponModel"/>, an audio source and the standard points (grips, sight, muzzle,
    /// casing port) - placed like a template gun's, or guessed from the mesh bounds - plus a
    /// finish, and optionally a <see cref="WeaponArchetype"/> with a template's stats, an audio
    /// profile and a VFX profile. Everything goes in Weapons/Types/&lt;Name&gt;/, and the weapon type is listed in the
    /// <see cref="WeaponCatalog"/> (unless "In the game" is off, for a test gun).
    ///
    /// Edit tab: pick a gun. Its finish, and per weapon type its Audio and its VFX (each a shared
    /// profile plus per-slot changes), change with one dropdown each, immediately - also on guns already spawned in Play mode. Points, optics,
    /// placement on a character and the rest are folded away below; dragging points needs the
    /// prefab open (one button).
    /// </summary>
    public class WeaponCreatorWindow : EditorWindow
    {
        private const string WeaponsFolder = "Assets/Fate/Assets/Weapons/Types";
        private const string TemplateModelPath = WeaponsFolder + "/N4_Rifle/N4_Rifle.prefab";
        private const string TemplateArchetypePath = WeaponsFolder + "/N4_Rifle/N4_Rifle.asset";

        private enum Tab { Create, Edit }

        private static readonly string[] TabNames = { "Create", "Edit" };

        [SerializeField] private Tab tab;
        [SerializeField] private string newName = "New_Weapon";
        [SerializeField] private GameObject mesh;
        [SerializeField] private WeaponModel templateModel;
        [SerializeField] private bool createArchetype = true;
        [SerializeField] private bool listInGame = true;
        [SerializeField] private WeaponArchetype templateArchetype;
        [SerializeField] private WeaponClass weaponClass;
        [SerializeField] private string newOpticName = "Optic";
        [SerializeField] private GameObject newOpticModel;
        [SerializeField] private WeaponFinish finish;
        [SerializeField] private WeaponAudioProfile audioProfile;
        [SerializeField] private WeaponVfxProfile vfxProfile;
        [SerializeField] private bool fromCopy;
        [SerializeField] private GameObject copySource;
        [SerializeField] private List<WeaponArchetype> copyTypes = new(); // the source's weapon types ticked for copying

        [SerializeField] private GameObject editTarget;
        [SerializeField] private GameObject replacementMesh;
        [SerializeField] private int meshChoice = -1;
        [SerializeField] private bool showFinishSlots;

        /// <summary>Sub tabs of the Edit tab, under the always-visible gun picker.</summary>
        private enum EditSection { Mesh, Finish, WeaponType, Audio, Vfx, Sockets, Optics, OnCharacter, Other }

        private static readonly string[] EditSectionNames = { "Mesh", "Finish", "Weapon Type", "Audio", "VFX", "Sockets", "Optics", "On a Character", "Other" };

        [SerializeField] private EditSection editSection;
        [SerializeField] private bool vfxPreviewOn;
        [SerializeField] private int vfxShown = VfxPreview.Bits(WeaponVfxSlot.MuzzleFlash, WeaponVfxSlot.Casing, WeaponVfxSlot.Tracer);
        [SerializeField] private int vfxArchetype;

        private readonly VfxPreview _vfx = new();
        private WeaponArchetype _vfxShownArchetype; // the weapon type the VFX tab previews, kept for the Scene GUI

        // The Optics tab edits the optic and sight sockets, so the Sockets dropdown leaves them out.
        private readonly WeaponModelHandles _handles = new() { CanCreate = true, IncludeOptics = false };
        private readonly Dictionary<WeaponModel, List<WeaponArchetype>> _users = new();
        private GameObject[] _modelPrefabs;
        private List<WeaponClass> _classes;
        private Vector2 _scroll;

        [MenuItem("Fate/Tools/Weapon Creator", priority = 202)]
        private static void Open() => GetWindow<WeaponCreatorWindow>("Weapon Creator");

        /// <summary>Opens the creator's Edit tab on <paramref name="model"/>'s prefab.</summary>
        public static void Edit(WeaponModel model)
        {
            var window = GetWindow<WeaponCreatorWindow>("Weapon Creator");
            window.tab = Tab.Edit;
            if (model == null)
                return;
            window.editTarget = model.gameObject;
            if (!Application.isPlaying)
                AssetDatabase.OpenAsset(model.gameObject);
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            Selection.selectionChanged += Repaint;
            EditorApplication.projectChanged += ForgetPrefabs;
            PrefabStage.prefabStageOpened += HandleStageChanged;
            PrefabStage.prefabStageClosing += HandleStageChanged;
            _handles.Picked += HandleSocketPicked;

            if (templateModel == null)
                templateModel = AssetDatabase.LoadAssetAtPath<WeaponModel>(TemplateModelPath);
            if (templateArchetype == null)
                templateArchetype = AssetDatabase.LoadAssetAtPath<WeaponArchetype>(TemplateArchetypePath);
            if (weaponClass == null && templateArchetype != null)
                weaponClass = templateArchetype.Class;
            if (audioProfile == null && templateArchetype != null)
                audioProfile = templateArchetype.AudioProfile;
            if (vfxProfile == null && templateArchetype != null)
                vfxProfile = templateArchetype.VfxProfile;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Selection.selectionChanged -= Repaint;
            EditorApplication.projectChanged -= ForgetPrefabs;
            PrefabStage.prefabStageOpened -= HandleStageChanged;
            PrefabStage.prefabStageClosing -= HandleStageChanged;
            _handles.Picked -= HandleSocketPicked;
            _handles.FlushSaves();
            _vfx.Clear();
        }

        // Live guns change during Play mode; keep the readouts current.
        private void OnInspectorUpdate()
        {
            if (Application.isPlaying)
                Repaint();
        }

        private void ForgetPrefabs()
        {
            _modelPrefabs = null;
            _classes = null;
            _users.Clear();
        }

        /// <summary>A socket was picked (dropdown or Scene view dot): show the Sockets tab, like the Character Creator.</summary>
        private void HandleSocketPicked()
        {
            // The VFX tab shows the muzzle and casing port sockets itself: stay there.
            bool vfxSocket = editSection == EditSection.Vfx && _handles.Selected is "muzzle" or "casingPort";
            if (_handles.Selected != null && !vfxSocket)
            {
                editSection = WeaponModelHandles.IsOpticSocket(_handles.Selected) ? EditSection.Optics : EditSection.Sockets;
                GUIUtility.keyboardControl = 0;
            }

            Repaint();
        }

        private void HandleStageChanged(PrefabStage stage)
        {
            _handles.Selected = null;
            Repaint();
        }

        /// <summary>The weapon prefab open in prefab mode, if any.</summary>
        private static WeaponModel StageModel()
        {
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null ? stage.prefabContentsRoot.GetComponent<WeaponModel>() : null;
        }

        /// <summary>The gun being edited (its prefab asset): the open weapon prefab, else the one picked.</summary>
        private WeaponModel EditAsset()
        {
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot.GetComponent<WeaponModel>() != null)
            {
                var open = AssetDatabase.LoadAssetAtPath<WeaponModel>(stage.assetPath);
                if (open != null)
                    editTarget = open.gameObject;
            }

            return editTarget != null ? editTarget.GetComponent<WeaponModel>() : null;
        }

        /// <summary>What edits apply to: the open prefab's contents when <paramref name="asset"/> is open, else the asset itself.</summary>
        private static WeaponModel EditModel(WeaponModel asset)
        {
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            WeaponModel open = StageModel();
            return open != null && stage.assetPath == AssetDatabase.GetAssetPath(asset) ? open : asset;
        }

        /// <summary>Saves an edited prefab asset (open prefabs save through the prefab stage instead).</summary>
        private static void SaveIfAsset(WeaponModel model)
        {
            if (model == null || !EditorUtility.IsPersistent(model))
                return;
            EditorUtility.SetDirty(model);
            PrefabUtility.SavePrefabAsset(model.gameObject);
        }

        /// <summary>Guns spawned in Play mode.</summary>
        private static IEnumerable<CarriedWeapon> LiveWeapons()
        {
            if (!Application.isPlaying)
                yield break;
            foreach (WeaponCarrier carrier in FindObjectsByType<WeaponCarrier>(FindObjectsSortMode.None))
            {
                foreach (CarriedWeapon carried in carrier.Carried)
                {
                    if (carried.Model != null && carried.Archetype != null)
                        yield return carried;
                }
            }
        }

        private List<WeaponArchetype> Users(WeaponModel asset)
        {
            if (_users.TryGetValue(asset, out List<WeaponArchetype> users))
                return users;
            users = AssetDatabase.FindAssets("t:WeaponArchetype")
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeaponArchetype>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(a => a != null && a.Model == asset)
                .OrderBy(a => a.DisplayName)
                .ToList();
            _users[asset] = users;
            return users;
        }

        // --- GUI ----------------------------------------------------------------------------------

        private void OnGUI()
        {
            tab = (Tab)EditorTabs.Main((int)tab, TabNames);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (tab == Tab.Create)
                DrawCreate();
            else
                DrawEdit();
            EditorGUILayout.EndScrollView();
        }

        private void DrawCreate()
        {
            fromCopy = EditorTabs.Sub(fromCopy ? 1 : 0, new[] { "From a mesh", "Copy of a gun" }) == 1;
            if (fromCopy)
            {
                DrawCopy();
                return;
            }

            EditorGUILayout.LabelField("Make a new gun from a mesh.", EditorStyles.miniLabel);
            newName = EditorGUILayout.TextField(new GUIContent("Name", "Asset and folder name, e.g. M9_Pistol."), newName);
            mesh =(GameObject)EditorGUILayout.ObjectField(new GUIContent("Mesh", "The gun's model file or prefab. Barrel along +Z, up +Y."), mesh, typeof(GameObject), false);
            templateModel = (WeaponModel)EditorGUILayout.ObjectField(new GUIContent("Copy sockets from", "Start the sockets (and in-hand / holster placement) where this gun has them. Empty = guess from the mesh bounds."), templateModel, typeof(WeaponModel), false);
            finish = WeaponLibraries.Popup(new GUIContent("Finish", "Materials for the gun, from the finish library."), finish, WeaponLibraries.Entries<WeaponFinish>().ToList(), "(mesh's own)");

            createArchetype = EditorGUILayout.Toggle(new GUIContent("Create weapon type", "Also make the weapon type (stats, sounds, effects) that uses the new gun - needed to carry it."), createArchetype);
            if (createArchetype)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    templateArchetype = (WeaponArchetype)EditorGUILayout.ObjectField(new GUIContent("Copy stats from", "Stats start as a copy of this weapon type's."), templateArchetype, typeof(WeaponArchetype), false);
                    weaponClass = ClassPopup(weaponClass);
                    audioProfile = WeaponLibraries.Popup(new GUIContent("Audio profile", "Its sounds (fire, dry fire, reload). Fine-tune per slot afterwards in the Edit tab."), audioProfile, WeaponLibraries.Profiles<WeaponAudioProfile>(), "(same as template)");
                    vfxProfile = WeaponLibraries.Popup(new GUIContent("VFX profile", "Its effects (muzzle flash, casing, tracer, impacts). Fine-tune per slot afterwards in the Edit tab."), vfxProfile, WeaponLibraries.Profiles<WeaponVfxProfile>(), "(same as template)");
                    listInGame = EditorGUILayout.Toggle(new GUIContent("In the game", "List it in the Weapon Catalog so it can be carried, synced over the network and handed out. Off for a test gun (switch it on later in the Edit tab)."), listInGame);
                }
            }

            string folder = $"{WeaponsFolder}/{newName}";
            EditorGUILayout.LabelField($"Goes in {folder}/", EditorStyles.miniLabel);

            string problem = CreateProblem(folder);
            if (problem != null)
                EditorGUILayout.HelpBox(problem, MessageType.None);

            using (new EditorGUI.DisabledScope(problem != null))
            {
                if (GUILayout.Button("Create Weapon", GUILayout.Height(24f)))
                    Create(folder);
            }
        }

        private static readonly GUIContent ClassLabel = new("Class", "Rifle, Shotgun, SMG... picks where it's shown on the body when not in hand (its preferred mounts), and so which draw / put-away animation plays. Classes live in Weapons/Classes.");

        /// <summary>A dropdown of every <see cref="WeaponClass"/> in the project.</summary>
        private WeaponClass ClassPopup(WeaponClass value)
        {
            if (_classes is not { Count: > 0 })
                _classes = AssetDatabase.FindAssets("t:WeaponClass")
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeaponClass>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(c => c != null)
                .OrderBy(c => c.name)
                .ToList();
            return WeaponLibraries.Popup(ClassLabel, value, _classes, "(none)");
        }

        /// <summary>
        /// The gun prefabs (every prefab under Assets/Fate with a <see cref="WeaponModel"/> on its
        /// root). An empty result isn't kept: right after a domain reload or during an import the
        /// asset database can briefly find nothing, and caching that left the pickers empty.
        /// </summary>
        private void LoadModelPrefabs()
        {
            if (_modelPrefabs is { Length: > 0 })
                return;

            _modelPrefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Fate" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(go => go != null && go.GetComponent<WeaponModel>() != null)
                .OrderBy(go => go.name)
                .ToArray();
        }

        /// <summary>Create tab, copy mode: a new gun that starts as a copy of an existing one and its weapon types.</summary>
        private void DrawCopy()
        {
            EditorGUILayout.LabelField("Make a new gun as a copy of an existing one - prefab, sockets, finish, optics and its weapon types.", EditorStyles.wordWrappedMiniLabel);
            newName = EditorGUILayout.TextField(new GUIContent("Name", "Asset and folder name, e.g. M9_Pistol."), newName);

            LoadModelPrefabs();
            int index = copySource != null ? Array.IndexOf(_modelPrefabs, copySource) : -1;
            string[] names = new[] { "(pick a gun)" }.Concat(_modelPrefabs.Select(go => go.name)).ToArray();
            int picked;
            using (new EditorGUILayout.HorizontalScope())
            {
                picked = EditorGUILayout.Popup(new GUIContent("Copy of", "The gun to copy."), index + 1, names);
                if (GUILayout.Button(new GUIContent("↻", "Look for guns again"), EditorStyles.miniButton, GUILayout.Width(24f)))
                    _modelPrefabs = null;
            }
            if (picked != index + 1)
                SetCopySource(picked == 0 ? null : _modelPrefabs[picked - 1]);

            WeaponModel source = copySource != null ? copySource.GetComponent<WeaponModel>() : null;
            List<WeaponArchetype> allTypes = source != null ? Users(source) : new List<WeaponArchetype>();
            copyTypes.RemoveAll(t => t == null || !allTypes.Contains(t));
            if (source != null)
            {
                if (allTypes.Count == 0)
                    EditorGUILayout.LabelField("It has no weapon type - only the prefab is copied.", EditorStyles.wordWrappedMiniLabel);
                else
                {
                    if (allTypes.Count > 1)
                        EditorGUILayout.HelpBox($"{source.name} is used by {allTypes.Count} weapon types. Tick only the ones the new gun should get a copy of.", MessageType.Info);
                    EditorGUILayout.LabelField("Weapon types to copy", EditorStyles.miniBoldLabel);
                    foreach (WeaponArchetype type in allTypes)
                    {
                        bool on = copyTypes.Contains(type);
                        string label = type.Class != null ? $"{type.name}  ({type.DisplayName}, {type.Class.DisplayName})" : $"{type.name}  ({type.DisplayName})";
                        if (EditorGUILayout.ToggleLeft(label, on) != on)
                        {
                            if (on) copyTypes.Remove(type);
                            else copyTypes.Add(type);
                        }
                    }
                }
            }
            List<WeaponArchetype> sourceTypes = allTypes.Where(copyTypes.Contains).ToList();

            using (new EditorGUI.DisabledScope(source != null && sourceTypes.Count == 0))
            {
                weaponClass = ClassPopup(weaponClass);
                listInGame = EditorGUILayout.Toggle(new GUIContent("In the game", "List the copied weapon types in the Weapon Catalog. Off for a test gun."), listInGame);
            }

            string folder = $"{WeaponsFolder}/{newName}";
            EditorGUILayout.LabelField($"Goes in {folder}/", EditorStyles.miniLabel);

            string problem = NameProblem(folder) ?? (source == null ? "Pick the gun to copy." : null);
            if (problem != null)
                EditorGUILayout.HelpBox(problem, MessageType.None);

            using (new EditorGUI.DisabledScope(problem != null))
            {
                if (GUILayout.Button("Create Copy", GUILayout.Height(24f)))
                    CreateCopy(folder, source, sourceTypes);
            }
        }

        /// <summary>Picks the gun to copy and starts the class at what its weapon type uses.</summary>
        private void SetCopySource(GameObject source)
        {
            copySource = source;
            copyTypes.Clear();
            WeaponModel model = source != null ? source.GetComponent<WeaponModel>() : null;
            List<WeaponArchetype> users = model != null ? Users(model) : new List<WeaponArchetype>();
            // Default to the gun's own type (same name as the prefab), else the first; never all of them.
            WeaponArchetype main = users.FirstOrDefault(a => a.name == source.name) ?? users.FirstOrDefault();
            if (main != null)
            {
                copyTypes.Add(main);
                weaponClass = main.Class;
            }
        }

        private string NameProblem(string folder)
        {
            if (string.IsNullOrWhiteSpace(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Give it a name that works as a file name.";
            if (newName.Contains(' '))
                return "Use underscores instead of spaces (Sniper_Rifle shows in game as \"Sniper Rifle\").";
            if (AssetDatabase.LoadAssetAtPath<Object>($"{folder}/{newName}.prefab") != null)
                return "A weapon with this name already exists.";
            if (AssetDatabase.IsValidFolder(folder))
                return $"The folder {folder} already exists - pick another name or clear it out first.";
            string clash = AssetDatabase.FindAssets($"{newName} t:WeaponArchetype")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == newName);
            if (clash != null)
                return $"A weapon type named {newName} already exists ({clash}).";
            return null;
        }

        private string CreateProblem(string folder) => NameProblem(folder) ?? (mesh == null ? "Pick the gun's mesh." : null);

        // Each section header is ended right away: Unity can't nest header groups, and list fields
        // (optics, holster poses) draw their own.
        private void DrawEdit()
        {
            WeaponModel asset = EditAsset();
            DrawPicker(asset);
            if (asset == null)
            {
                EditorGUILayout.HelpBox("Pick a gun above.", MessageType.Info);
                return;
            }

            WeaponModel model = EditModel(asset);
            bool open = model != asset;

            // Like the Character Creator: outside Play mode you edit the open prefab (saved with
            // it - Ctrl+S, or Auto Save), so picking a gun opens it. In Play mode edits go to the
            // asset and to spawned guns right away.
            if (!open && !Application.isPlaying)
            {
                EditorGUILayout.HelpBox("This is the prefab asset - open it to edit.", MessageType.Info);
                if (GUILayout.Button("Open Prefab"))
                    AssetDatabase.OpenAsset(asset.gameObject);
                return;
            }

            if (Application.isPlaying)
                EditorGUILayout.LabelField("Live: changes go to the prefab and weapon type assets and to spawned guns right away.", EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.Space(4f);
            editSection = (EditSection)EditorTabs.Sub((int)editSection, EditSectionNames);
            switch (editSection)
            {
                case EditSection.Mesh: DrawMesh(asset, model); break;
                case EditSection.Finish: DrawFinish(asset, model); break;
                case EditSection.WeaponType: DrawWeaponTypes(asset, model); break;
                case EditSection.Audio: DrawEffectsTab(asset, DrawAudio, "sounds"); break;
                case EditSection.Vfx: DrawVfxTab(asset, model, open); break;
                case EditSection.Sockets: DrawPoints(asset, model, open); break;
                case EditSection.Optics: DrawOptics(asset, model, open); break;
                case EditSection.OnCharacter: DrawOnCharacter(asset, model); break;
                case EditSection.Other: DrawOther(model); break;
            }
        }

        /// <summary>Audio / VFX tab: per weapon type using this gun (they each have their own).</summary>
        private void DrawEffectsTab(WeaponModel asset, System.Action<WeaponArchetype> draw, string what)
        {
            List<WeaponArchetype> users = Users(asset);
            if (users.Count == 0)
            {
                EditorGUILayout.HelpBox($"No weapon type uses this gun yet - {what} belong to a weapon type (Weapon Type tab).", MessageType.None);
                return;
            }

            foreach (WeaponArchetype archetype in users)
            {
                if (users.Count > 1)
                    EditorGUILayout.LabelField(archetype.DisplayName, EditorStyles.boldLabel);
                draw(archetype);
                EditorGUILayout.Space(4f);
            }
        }

        /// <summary>The weapon prefabs in the project. Outside Play mode picking one opens it.</summary>
        private void DrawPicker(WeaponModel current)
        {
            LoadModelPrefabs();
            int index = current != null ? Array.IndexOf(_modelPrefabs, current.gameObject) : -1;
            string[] names = new[] { "(pick a gun)" }.Concat(_modelPrefabs.Select(go => go.name)).ToArray();
            int picked;
            using (new EditorGUILayout.HorizontalScope())
            {
                picked = EditorGUILayout.Popup("Gun", index + 1, names);
                if (GUILayout.Button(new GUIContent("↻", "Look for guns again"), EditorStyles.miniButton, GUILayout.Width(24f)))
                    _modelPrefabs = null;
                using (new EditorGUI.DisabledScope(current == null))
                {
                    if (GUILayout.Button(new GUIContent("Duplicate", "Make a new gun as a copy of this one (Create tab)."), EditorStyles.miniButton, GUILayout.Width(70f)))
                    {
                        tab = Tab.Create;
                        fromCopy = true;
                        SetCopySource(current.gameObject);
                        newName = $"{current.name}_Copy";
                        GUIUtility.keyboardControl = 0;
                        GUIUtility.ExitGUI();
                    }
                }
            }

            if (picked == index + 1 || picked == 0)
                return;

            editTarget = _modelPrefabs[picked - 1];
            _handles.Selected = null;
            if (!Application.isPlaying)
                AssetDatabase.OpenAsset(editTarget);
        }

        // --- Mesh ---------------------------------------------------------------------------------

        /// <summary>The gun's art: which child is the mesh, and swapping it for another model.</summary>
        private void DrawMesh(WeaponModel asset, WeaponModel model)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Mesh", EditorStyles.boldLabel);
                List<Transform> candidates = MeshCandidates(model);
                if (candidates.Count == 0)
                {
                    EditorGUILayout.LabelField("No mesh object found under the gun.", EditorStyles.miniLabel);
                    return;
                }

                Transform current = CurrentMesh(model, candidates);
                if (candidates.Count > 1 || model.MeshRoot == null)
                {
                    string[] names = candidates.Select(c => c.name).ToArray();
                    int index = candidates.IndexOf(current);
                    int picked = EditorGUILayout.Popup(new GUIContent("Current mesh", "The object that gets replaced. Guessed when the gun doesn't say."), index, names);
                    if (picked != index)
                        meshChoice = candidates[picked].GetSiblingIndex();
                }
                else
                {
                    EditorGUILayout.LabelField("Current mesh", current.name);
                }

                replacementMesh = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Replace with", "A model file or prefab. Barrel along +Z, up +Y."), replacementMesh, typeof(GameObject), false);
                using (new EditorGUI.DisabledScope(replacementMesh == null))
                {
                    if (GUILayout.Button(new GUIContent("Swap Mesh", "Replaces the art and keeps the gun's sockets, finish, optics on the gun body and everything else.")))
                    {
                        if (EditorUtility.DisplayDialog("Swap mesh",
                                $"Replace '{current.name}' in {asset.name} with '{replacementMesh.name}'?\n\nGrips, sight, muzzle and casing port are kept where they are - move them onto the new mesh afterwards. Parts of the old mesh (its magazine, bolt, optics built into it) go with it.",
                                "Swap", "Cancel"))
                        {
                            SwapMesh(asset, model, current.GetSiblingIndex(), replacementMesh);
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                if (Application.isPlaying)
                    EditorGUILayout.LabelField("Guns already spawned keep the old mesh until they're spawned again.", EditorStyles.miniLabel);
            }
        }

        /// <summary>Direct children of the gun with mesh renderers that aren't points or optics.</summary>
        private static List<Transform> MeshCandidates(WeaponModel model)
        {
            var points = new HashSet<Transform>(WeaponModelHandles.Points.Select(p => WeaponModelHandles.Resolve(model, p.Key, null)).Where(t => t != null));
            var result = new List<Transform>();
            foreach (Transform child in model.transform)
            {
                if (points.Contains(child) || model.Optics.Any(o => o.root == child))
                    continue;
                if (child.GetComponentsInChildren<Renderer>(true).Any(r => r is MeshRenderer or SkinnedMeshRenderer))
                    result.Add(child);
            }

            return result;
        }

        private Transform CurrentMesh(WeaponModel model, List<Transform> candidates)
        {
            if (meshChoice >= 0 && meshChoice < model.transform.childCount && candidates.Contains(model.transform.GetChild(meshChoice)))
                return model.transform.GetChild(meshChoice);
            if (model.MeshRoot != null && candidates.Contains(model.MeshRoot))
                return model.MeshRoot;
            return candidates.OrderByDescending(c => c.GetComponentsInChildren<Renderer>(true).Length).First();
        }

        /// <summary>
        /// Replaces the mesh child (at <paramref name="siblingIndex"/>) with <paramref name="newMesh"/>,
        /// in the open prefab or straight in the asset. Points inside the old mesh are moved out first
        /// (kept where they are); parts that belonged to it (magazine, bolt, optics built into it) are
        /// cleared and reported. Finish slots are refilled and the finish reapplied.
        /// </summary>
        private void SwapMesh(WeaponModel asset, WeaponModel model, int siblingIndex, GameObject newMesh)
        {
            bool open = model != asset;
            string path = AssetDatabase.GetAssetPath(asset);
            GameObject root = open ? model.gameObject : PrefabUtility.LoadPrefabContents(path);
            var lost = new List<string>();

            try
            {
                var gun = root.GetComponent<WeaponModel>();
                Transform old = root.transform.GetChild(siblingIndex);
                if (PrefabUtility.IsOutermostPrefabInstanceRoot(old.gameObject))
                    PrefabUtility.UnpackPrefabInstance(old.gameObject, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

                var so = new SerializedObject(gun);

                // Optics built into the old mesh go with it.
                SerializedProperty optics = so.FindProperty("optics");
                var lostOptics = new List<Transform>();
                for (int i = optics.arraySize - 1; i >= 0; i--)
                {
                    SerializedProperty optic = optics.GetArrayElementAtIndex(i);
                    if (optic.FindPropertyRelative("root").objectReferenceValue is Transform opticRoot && opticRoot.IsChildOf(old))
                    {
                        lost.Add($"optic '{optic.FindPropertyRelative("name").stringValue}'");
                        lostOptics.Add(opticRoot);
                        optics.DeleteArrayElementAtIndex(i);
                    }
                }

                // Mesh parts.
                foreach ((string field, string label) in new[] { ("magazine", "magazine"), ("bolt", "bolt") })
                {
                    SerializedProperty part = so.FindProperty(field);
                    if (part.objectReferenceValue is Transform t && t.IsChildOf(old))
                    {
                        part.objectReferenceValue = null;
                        lost.Add(label);
                    }
                }

                so.ApplyModifiedPropertiesWithoutUndo();

                // Points (grips, muzzle, casing port, sights) are kept: moved out of the old mesh.
                foreach (WeaponModelHandles.Point point in WeaponModelHandles.Points.Where(p => p.Creatable))
                {
                    Transform t = WeaponModelHandles.Resolve(gun, point.Key, null);
                    if (t != null && t.IsChildOf(old))
                        t.SetParent(root.transform, true);
                }

                foreach (WeaponSightPoint sight in old.GetComponentsInChildren<WeaponSightPoint>(true))
                {
                    if (!lostOptics.Any(o => sight.transform.IsChildOf(o)))
                        sight.transform.SetParent(root.transform, true);
                }

                var created = PrefabUtility.InstantiatePrefab(newMesh, root.transform) as GameObject;
                if (created == null)
                    created = Instantiate(newMesh, root.transform);
                created.transform.SetLocalPositionAndRotation(old.localPosition, old.localRotation);
                created.transform.SetSiblingIndex(siblingIndex);
                DestroyImmediate(old.gameObject);

                so = new SerializedObject(gun);
                so.FindProperty("meshRoot").objectReferenceValue = created.transform;
                so.ApplyModifiedPropertiesWithoutUndo();

                FillFinishSlots(gun, false);
                if (gun.Finish != null)
                    gun.ApplyFinish(gun.Finish);

                if (open)
                    EditorSceneManager.MarkSceneDirty(PrefabStageUtility.GetCurrentPrefabStage().scene);
                else
                    PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                if (!open)
                    PrefabUtility.UnloadPrefabContents(root);
            }

            meshChoice = -1;
            replacementMesh = null;
            editSection = EditSection.Sockets; // next step: move the sockets
            string message = $"Swapped {asset.name}'s mesh for {newMesh.name}. Move the sockets (grips, sight, muzzle) onto it.";
            if (lost.Count > 0)
                message += $"\n\nThese were part of the old mesh and need picking again: {string.Join(", ", lost)}.";
            EditorUtility.DisplayDialog("Mesh swapped", message, "OK");
        }

        // --- Finish -------------------------------------------------------------------------------

        private void DrawFinish(WeaponModel asset, WeaponModel model)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Finish", EditorStyles.boldLabel);
                List<WeaponFinish> finishes = WeaponLibraries.Entries<WeaponFinish>().ToList();
                if (finishes.Count == 0)
                    EditorGUILayout.HelpBox("No finishes yet - add some in Fate > Tools > Weapon Libraries.", MessageType.None);

                WeaponFinish picked = WeaponLibraries.Popup(new GUIContent("Finish", "The gun's materials. Applies immediately, also to spawned guns."), model.Finish, finishes, "(mesh's own)");
                if (picked != model.Finish && picked != null)
                    SetFinish(asset, model, picked);

                using (new EditorGUI.IndentLevelScope())
                {
                    showFinishSlots = EditorGUILayout.Foldout(showFinishSlots, "Material slots (advanced)", true);
                    if (showFinishSlots)
                    {
                        EditorGUILayout.LabelField("Which of the gun's materials a finish replaces. Filled in automatically the first time.", EditorStyles.miniLabel);
                        var so = new SerializedObject(model);
                        EditorGUILayout.PropertyField(so.FindProperty("finishSlots"), new GUIContent("Slots"), true);
                        if (so.ApplyModifiedProperties())
                            SaveIfAsset(model);
                        if (GUILayout.Button(new GUIContent("Refill From Renderers", "Every material slot of the gun's mesh renderers (not optics), matched to library finishes where their materials are already used.")))
                        {
                            FillFinishSlots(model, true);
                            SaveIfAsset(model);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Puts <paramref name="newFinish"/> on the gun (filling its material slots first if it has
        /// none) and on every spawned copy whose weapon type doesn't have its own finish.
        /// </summary>
        private void SetFinish(WeaponModel asset, WeaponModel model, WeaponFinish newFinish)
        {
            if (model.FinishSlots.Count == 0)
                FillFinishSlots(model, true);

            var touched = new List<Object> { model };
            touched.AddRange(model.FinishSlots.Where(slot => slot.renderer != null).Select(slot => (Object)slot.renderer).Distinct());
            Undo.RecordObjects(touched.ToArray(), "Change finish");
            model.ApplyFinish(newFinish);
            SaveIfAsset(model);

            foreach (CarriedWeapon live in LiveWeapons())
            {
                if (live.Archetype.Model == asset && live.Archetype.Finish == null)
                    ApplyFinishLike(live.Model, model, newFinish);
            }
        }

        /// <summary>
        /// Re-skins <paramref name="target"/> (a spawned copy) using <paramref name="source"/>'s
        /// finish slots, matched by path - so it works even on copies spawned before the slots existed.
        /// </summary>
        private static void ApplyFinishLike(WeaponModel target, WeaponModel source, WeaponFinish newFinish)
        {
            if (target == null || source == null || newFinish == null)
                return;

            foreach (WeaponModel.FinishSlot slot in source.FinishSlots)
            {
                if (slot.renderer == null)
                    continue;
                string path = AnimationUtility.CalculateTransformPath(slot.renderer.transform, source.transform);
                Transform t = string.IsNullOrEmpty(path) ? target.transform : target.transform.Find(path);
                if (t == null || !t.TryGetComponent(out Renderer renderer))
                    continue;

                Material[] materials = renderer.sharedMaterials;
                Material material = newFinish.Get(slot.finishMaterial);
                if (slot.materialSlot < 0 || slot.materialSlot >= materials.Length || material == null)
                    continue;
                materials[slot.materialSlot] = material;
                renderer.sharedMaterials = materials;
            }
        }

        /// <summary>
        /// Lists every material slot on the gun's mesh renderers (optics excluded) as a finish slot.
        /// Each takes the finish material that's there now, when a library finish uses it.
        /// </summary>
        private static void FillFinishSlots(WeaponModel model, bool undo)
        {
            List<WeaponFinish> finishes = WeaponLibraries.Entries<WeaponFinish>().ToList();
            if (model.Finish != null)
                finishes.Insert(0, model.Finish);

            var so = new SerializedObject(model);
            SerializedProperty list = so.FindProperty("finishSlots");
            list.ClearArray();

            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not (MeshRenderer or SkinnedMeshRenderer))
                    continue;
                if (model.Optics.Any(optic => optic.root != null && renderer.transform.IsChildOf(optic.root)))
                    continue;

                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    int match = -1;
                    foreach (WeaponFinish candidate in finishes)
                    {
                        match = candidate.Materials.ToList().IndexOf(materials[i]);
                        if (match >= 0)
                            break;
                    }

                    list.arraySize++;
                    SerializedProperty slot = list.GetArrayElementAtIndex(list.arraySize - 1);
                    slot.FindPropertyRelative("renderer").objectReferenceValue = renderer;
                    slot.FindPropertyRelative("materialSlot").intValue = i;
                    slot.FindPropertyRelative("finishMaterial").intValue = match >= 0 ? match : i;
                }
            }

            if (undo)
                so.ApplyModifiedProperties();
            else
                so.ApplyModifiedPropertiesWithoutUndo();
        }

        // --- Weapon type, audio, VFX --------------------------------------------------------------

        /// <summary>
        /// Per weapon type using this gun: its settings (catalog, class, own finish), then separate
        /// Audio and VFX sections - each a shared profile plus per-slot changes. All live.
        /// </summary>
        private void DrawWeaponTypes(WeaponModel asset, WeaponModel model)
        {
            List<WeaponArchetype> users = Users(asset);
            if (users.Count == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("Weapon type", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("No weapon type uses this gun yet - it can't be carried until one does.", EditorStyles.wordWrappedMiniLabel);
                }
            }

            foreach (WeaponArchetype archetype in users)
                DrawWeaponTypeEffects(model, archetype, users.Count > 1);

            if (GUILayout.Button(new GUIContent("Add Weapon Type For This Gun", "A new weapon type next to the prefab, with stats copied from the Create tab's 'Copy stats from'.")))
            {
                string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(asset))!.Replace('\\', '/');
                string file = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{asset.name}.asset");
                WeaponArchetype added = CreateArchetype(file, asset, Path.GetFileNameWithoutExtension(file));
                WeaponCatalogs.SetListed(added, true);
                Selection.activeObject = added;
                _users.Remove(asset);
            }
        }

        private void DrawWeaponTypeEffects(WeaponModel model, WeaponArchetype archetype, bool several)
        {
            var so = new SerializedObject(archetype);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(several ? $"Weapon type: {archetype.DisplayName}" : "Weapon type", EditorStyles.boldLabel);
                    if (GUILayout.Button("Select", EditorStyles.miniButton, GUILayout.Width(50f)))
                        Selection.activeObject = archetype;
                }

                WeaponCatalogs.Toggle(archetype);

                SerializedProperty classProp = so.FindProperty("weaponClass");
                var currentClass = classProp.objectReferenceValue as WeaponClass;
                WeaponClass pickedClass = ClassPopup(currentClass);
                if (pickedClass != currentClass)
                {
                    classProp.objectReferenceValue = pickedClass;
                    so.ApplyModifiedProperties();
                }

                if (several)
                {
                    SerializedProperty ownFinish = so.FindProperty("finish");
                    var currentFinish = ownFinish.objectReferenceValue as WeaponFinish;
                    WeaponFinish pickedFinish = WeaponLibraries.Popup(new GUIContent("Own finish", "A different finish for this weapon type only (e.g. a gold sniper sharing the rifle mesh)."), currentFinish, WeaponLibraries.Entries<WeaponFinish>().ToList(), "(gun's finish)");
                    if (pickedFinish != currentFinish)
                    {
                        ownFinish.objectReferenceValue = pickedFinish;
                        so.ApplyModifiedProperties();
                        foreach (CarriedWeapon live in LiveWeapons())
                        {
                            if (live.Archetype == archetype)
                                ApplyFinishLike(live.Model, model, pickedFinish != null ? pickedFinish : model.Finish);
                        }
                    }
                }
            }

            EditorGUILayout.Space(4f);
        }

        /// <summary>The weapon type's sounds: a weapon audio profile plus its own per-slot changes. Live.</summary>
        internal static void DrawAudio(WeaponArchetype archetype) =>
            ProfileSectionGUI.Draw<WeaponAudioProfile, WeaponSoundSlot, WeaponSoundCue>("Audio", archetype, "audioProfile", "WeaponAudio_",
                WeaponAudioProfile.Slots, cue => cue.Slot,
                (profile, slot) => profile.Get(slot), (profile, slot, cue) => profile.Set(slot, cue),
                slot => archetype.EffectOverrides.Get(slot), (slot, cue) => archetype.EffectOverrides.Set(slot, cue),
                archetype.EffectOverrides.ClearSounds, new string[0], "sound");

        /// <summary>The weapon type's effects: a weapon VFX profile plus its own per-slot changes. Live.</summary>
        internal static void DrawVfx(WeaponArchetype archetype) =>
            ProfileSectionGUI.Draw<WeaponVfxProfile, WeaponVfxSlot, WeaponVfx>("VFX", archetype, "vfxProfile", "WeaponVfx_",
                WeaponVfxProfile.Slots, vfx => vfx.Slot,
                (profile, slot) => profile.Get(slot), (profile, slot, vfx) => profile.Set(slot, vfx),
                slot => archetype.EffectOverrides.Get(slot), (slot, vfx) => archetype.EffectOverrides.Set(slot, vfx),
                archetype.EffectOverrides.ClearVfx, new string[0], "effect");

        /// <summary>The VFX tab: the weapon type's effects, then a Scene preview of them on the open gun with the sockets they spawn at.</summary>
        private void DrawVfxTab(WeaponModel asset, WeaponModel model, bool open)
        {
            DrawEffectsTab(asset, DrawVfx, "effects");
            List<WeaponArchetype> users = Users(asset);
            if (users.Count == 0)
            {
                _vfxShownArchetype = null;
                return;
            }

            if (users.Count > 1)
                vfxArchetype = EditorGUILayout.Popup(new GUIContent("Preview", "Which weapon type's effects to preview."), Mathf.Clamp(vfxArchetype, 0, users.Count - 1), users.Select(u => u.DisplayName).ToArray());
            WeaponArchetype archetype = _vfxShownArchetype = users[Mathf.Clamp(vfxArchetype, 0, users.Count - 1)];

            string note = open ? null : "Open the gun's prefab to preview its effects (in Play mode, fire it instead).";
            if (VfxPreview.DrawControls(ref vfxPreviewOn, ref vfxShown, WeaponVfxProfile.Slots, archetype.Vfx, GunSpawnsAt, note, _vfx))
                SceneView.RepaintAll();

            if (!open)
                return;
            EditorGUILayout.LabelField("Placement", EditorStyles.boldLabel);
            _handles.DrawPoint(model, new[] { model }, "muzzle", "Muzzle (flash, tracer)");
            _handles.DrawPoint(model, new[] { model }, "casingPort", "Casing port (casing; it's thrown along blue +Z)");
            if (model.CasingPort == null || model.Muzzle == model.transform)
                EditorGUILayout.LabelField("Missing sockets can be made in the Sockets tab.", EditorStyles.wordWrappedMiniLabel);
        }

        /// <summary>The weapon type whose effects the preview plays on <paramref name="asset"/> (the VFX tab's pick).</summary>
        private WeaponArchetype PreviewedArchetype(WeaponModel asset)
        {
            if (asset == null)
                return null;
            if (_vfxShownArchetype != null && _vfxShownArchetype.Model == asset)
                return _vfxShownArchetype;
            List<WeaponArchetype> users = Users(asset);
            return users.Count == 0 ? null : _vfxShownArchetype = users[Mathf.Clamp(vfxArchetype, 0, users.Count - 1)];
        }

        internal static string GunSpawnsAt(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.MuzzleFlash => "Spawns on the Muzzle socket, facing along it.",
            WeaponVfxSlot.Tracer => "Flies from the Muzzle socket to where the shot lands (shown slowed down, straight ahead).",
            WeaponVfxSlot.Casing => "Spawns at the Casing port socket and is thrown along its blue +Z (shown still).",
            WeaponVfxSlot.SurfaceImpact => "Spawns where a shot hits a surface, facing out of it (shown on a pretend wall in front of the muzzle).",
            WeaponVfxSlot.FleshImpact => "Spawns where a shot hits a character (shown on a pretend wall in front of the muzzle).",
            _ => "",
        };

        /// <summary>Shows the ticked effects of <paramref name="archetype"/> on <paramref name="model"/> (or nothing when <paramref name="on"/> is off).</summary>
        internal static void SyncGunVfx(VfxPreview preview, bool on, int shown, WeaponArchetype archetype, WeaponModel model)
        {
            if (!on || archetype == null || model == null)
            {
                preview.Clear();
                return;
            }

            var keep = new List<string>();
            foreach (WeaponVfxSlot slot in WeaponVfxProfile.Slots)
            {
                WeaponVfx vfx = archetype.Vfx(slot);
                if (vfx == null || !VfxPreview.IsShown(shown, slot))
                    continue;
                string key = slot.ToString();
                keep.Add(key);
                WeaponVfxSlot at = slot;
                preview.Set(key, vfx, VfxPreview.SlotName(slot), (out Pose pose, out UnityEngine.SceneManagement.Scene scene) =>
                {
                    scene = model != null ? model.gameObject.scene : default;
                    return VfxPreview.WeaponSpot(model, at, out pose);
                });
            }

            preview.Keep(keep);
            if (VfxPreview.IsShown(shown, WeaponVfxSlot.SurfaceImpact) && archetype.Vfx(WeaponVfxSlot.SurfaceImpact) != null
                || VfxPreview.IsShown(shown, WeaponVfxSlot.FleshImpact) && archetype.Vfx(WeaponVfxSlot.FleshImpact) != null)
                VfxPreview.DrawImpactWall(model);
            preview.DrawLabels();
        }

        // --- Points, optics, placement, other -----------------------------------------------------

        private void DrawPoints(WeaponModel asset, WeaponModel model, bool open)
        {
            if (open)
            {
                EditorGUILayout.LabelField("Scene view: click a dot (or Handle here) to drag it with the Move or Rotate tool. Barrel along +Z.", EditorStyles.wordWrappedMiniLabel);
                _handles.ShowDots = EditorGUILayout.ToggleLeft("Show all sockets in the Scene view", _handles.ShowDots);
                _handles.CanCreate = true;
                _handles.DrawList(model, new[] { model });
                return;
            }

            EditorGUILayout.LabelField("Numbers only in Play mode - stop and open the prefab (or use the Character Creator on a pawn) to drag them.", EditorStyles.wordWrappedMiniLabel);
            _handles.CanCreate = false;
            var targets = new List<WeaponModel> { asset };
            targets.AddRange(LiveWeapons().Where(w => w.Archetype.Model == asset).Select(w => w.Model));
            _handles.DrawList(asset, targets);
        }

        /// <summary>
        /// One optic at a time, like sockets: pick it, fit it (show only it), move it and its sight
        /// with handles, set its cant. Aiming puts the optic's Sight socket on the camera with the
        /// barrel down the view - so the sight's position is the ADS offset.
        /// </summary>
        private void DrawOptics(WeaponModel asset, WeaponModel model, bool open)
        {
            EditorGUILayout.LabelField("Sight attachments. A weapon type fits one by name and only that one is shown and aimed through. Aiming down sights puts the optic's Sight socket exactly on the camera, with the barrel pointing down the view - so where the sight sits is the ADS offset.", EditorStyles.wordWrappedMiniLabel);

            var targets = new List<WeaponModel> { model };
            if (!open)
                targets.AddRange(LiveWeapons().Where(w => w.Archetype.Model == asset).Select(w => w.Model));

            var so = new SerializedObject(model);
            SerializedProperty optics = so.FindProperty("optics");
            if (optics.arraySize == 0)
            {
                EditorGUILayout.HelpBox("No optics. The gun aims through the first sight in its Sights list, if it has one.", MessageType.None);
            }
            else
            {
                string[] names = Enumerable.Range(0, optics.arraySize)
                    .Select(i => optics.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue).ToArray();
                int index = WeaponModelHandles.OpticIndex(so, _handles.Optic);

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        int picked = EditorGUILayout.Popup(new GUIContent("Optic", "Pick the optic to edit; it's fitted (the only one shown) while editing."), index, names);
                        if (picked != index)
                        {
                            index = picked;
                            _handles.Optic = names[picked];
                            _handles.Selected = null;
                            if (open)
                                FitOptic(model, names[picked]);
                            GUIUtility.keyboardControl = 0;
                        }

                        using (new EditorGUI.DisabledScope(!open))
                        {
                            if (GUILayout.Button(new GUIContent("Fit", "Show only this optic, in its fitted pose, as a weapon type using it would."), EditorStyles.miniButtonLeft, GUILayout.Width(40f)))
                                FitOptic(model, names[index]);
                            if (GUILayout.Button(new GUIContent("Remove", "Remove this optic and delete its object from the prefab."), EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                            {
                                RemoveOptic(model, index);
                                GUIUtility.ExitGUI();
                            }
                        }
                    }

                    SerializedProperty element = optics.GetArrayElementAtIndex(index);
                    string users = string.Join(", ", Users(asset).Where(a => a.Optic == names[index] || (string.IsNullOrEmpty(a.Optic) && index == 0)).Select(a => a.DisplayName));
                    EditorGUILayout.LabelField($"Fitted by: {(users.Length > 0 ? users : "no weapon type")}", EditorStyles.miniLabel);

                    EditorGUI.BeginChangeCheck();
                    string renamed = EditorGUILayout.DelayedTextField(new GUIContent("Name", "Weapon types pick their optic by this name."), names[index]);
                    EditorGUILayout.PropertyField(element.FindPropertyRelative("setPose"), new GUIContent("Own fitted pose", "When fitted, move the optic to the pose below (the Optic handle edits it). Off: it stays where it is in the model."));
                    EditorGUILayout.PropertyField(element.FindPropertyRelative("aimRotation"), new GUIContent("Cant while aiming", "Rotation applied while aiming through it, e.g. z = 45 for a canted optic; 0 when upright."));
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (renamed != names[index] && !string.IsNullOrWhiteSpace(renamed))
                        {
                            element.FindPropertyRelative("name").stringValue = renamed;
                            _handles.Optic = renamed;
                        }

                        if (so.ApplyModifiedProperties())
                            SaveIfAsset(model);
                    }

                    EditorGUILayout.Space(2f);
                    _handles.DrawPoint(model, targets, WeaponModelHandles.OpticKey, "Optic");
                    EditorGUILayout.Space(2f);
                    _handles.DrawPoint(model, targets, WeaponModelHandles.SightKey, "Sight (goes on the camera when aiming)");

                    using (new EditorGUI.DisabledScope(SceneView.lastActiveSceneView == null || WeaponModelHandles.Resolve(model, WeaponModelHandles.SightKey, _handles.Optic) == null))
                    {
                        if (GUILayout.Button(new GUIContent("Look Through Sight", "Put the Scene view camera on the sight, looking down the barrel - roughly the aim-down-sights view (the game's aim field of view may differ). Press again after moving the sight.")))
                            LookThroughSight(model);
                    }
                }
            }

            if (!open)
            {
                EditorGUILayout.LabelField("Stop Play mode and open the prefab to add or remove optics.", EditorStyles.miniLabel);
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Add an optic", EditorStyles.boldLabel);
            newOpticName = EditorGUILayout.TextField(new GUIContent("Name", "Weapon types pick their optic by this name."), newOpticName);
            using (new EditorGUILayout.HorizontalScope())
            {
                newOpticModel = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Model", "An optic prefab or model file. Placed on top of the gun; drag it into place with the Optic handle."), newOpticModel, typeof(GameObject), false);
                using (new EditorGUI.DisabledScope(newOpticModel == null || string.IsNullOrWhiteSpace(newOpticName)))
                {
                    if (GUILayout.Button("Add Optic", EditorStyles.miniButton, GUILayout.Width(80f)))
                        AddOpticFromModel(model, newOpticModel, newOpticName);
                }
            }

            Transform selected = Selection.activeTransform;
            bool canAdd = selected != null && selected != model.transform && selected.IsChildOf(model.transform);
            using (new EditorGUI.DisabledScope(!canAdd || string.IsNullOrWhiteSpace(newOpticName)))
            {
                if (GUILayout.Button(new GUIContent("Use Selected Object As Optic", "The selected object (already in the prefab) becomes the optic; a sight socket is added on top of it."), EditorStyles.miniButton))
                    AddOptic(model, selected, newOpticName);
            }
        }

        /// <summary>Instantiates <paramref name="opticModel"/> on top of the gun and makes it an optic.</summary>
        private void AddOpticFromModel(WeaponModel model, GameObject opticModel, string opticName)
        {
            // On top of the gun body, a little behind the middle (measured before the optic exists).
            Bounds gun = MeshCandidates(model).SelectMany(c => c.GetComponentsInChildren<Renderer>(true)).Select(r => r.bounds)
                .DefaultIfEmpty(new Bounds(model.transform.position, Vector3.one * 0.2f))
                .Aggregate((a, b) => { a.Encapsulate(b); return a; });

            var instance = PrefabUtility.InstantiatePrefab(opticModel, model.transform) as GameObject;
            if (instance == null)
                instance = Instantiate(opticModel, model.transform);
            Undo.RegisterCreatedObjectUndo(instance, "Add optic");
            instance.name = opticName;
            instance.transform.SetPositionAndRotation(new Vector3(gun.center.x, gun.max.y, gun.center.z) - model.transform.forward * gun.extents.z * 0.2f, model.transform.rotation);

            AddOptic(model, instance.transform, opticName, ownPose: true);
            FitOptic(model, opticName);
            _handles.Selected = WeaponModelHandles.OpticKey; // first: drag the optic into place
        }

        private void RemoveOptic(WeaponModel model, int index)
        {
            WeaponModel.Optic optic = model.Optics[index];
            if (!EditorUtility.DisplayDialog("Remove Optic", $"Remove the optic '{optic.name}' and delete its object from the prefab? Weapon types fitting it fall back to the first optic.", "Remove", "Cancel"))
                return;

            var so = new SerializedObject(model);
            so.FindProperty("optics").DeleteArrayElementAtIndex(index);
            so.ApplyModifiedProperties();
            if (optic.root != null && optic.root != model.transform && optic.root.IsChildOf(model.transform))
                Undo.DestroyObjectImmediate(optic.root.gameObject);
            _handles.Selected = null;
            _handles.Optic = model.Optics.Count > 0 ? model.Optics[0].name : null;
            SceneView.RepaintAll();
        }

        /// <summary>Puts the Scene view camera on the sight, looking down the barrel (roughly the ADS view).</summary>
        private void LookThroughSight(WeaponModel model)
        {
            Transform sight = WeaponModelHandles.Resolve(model, WeaponModelHandles.SightKey, _handles.Optic);
            SceneView view = SceneView.lastActiveSceneView;
            if (sight == null || view == null)
                return;

            var eye = new GameObject("[Look Through Sight]") { hideFlags = HideFlags.HideAndDontSave };
            eye.transform.SetPositionAndRotation(sight.position, Quaternion.LookRotation(model.Muzzle.forward, model.transform.up));
            view.AlignViewToObject(eye.transform);
            DestroyImmediate(eye);
            view.Repaint();
        }

        private void DrawOnCharacter(WeaponModel asset, WeaponModel model)
        {
            EditorGUILayout.LabelField("Easiest to tune visually in the Character Creator (Weapon Preview → Model tuning).", EditorStyles.wordWrappedMiniLabel);
            var so = new SerializedObject(model);
            string[] fields = { "inHandOffset", "inHandRotation", "holsterPosition", "holsterRotation", "holsterOverrides" };
            foreach (string field in fields)
                EditorGUILayout.PropertyField(so.FindProperty(field), true);
            if (!so.ApplyModifiedProperties())
                return;

            SaveIfAsset(model);
            foreach (CarriedWeapon live in LiveWeapons())
            {
                if (live.Archetype.Model != asset)
                    continue;
                var liveSo = new SerializedObject(live.Model);
                foreach (string field in fields)
                    liveSo.CopyFromSerializedProperty(so.FindProperty(field));
                liveSo.ApplyModifiedPropertiesWithoutUndo();
            }

            foreach (WeaponSwitcher switcher in Application.isPlaying ? FindObjectsByType<WeaponSwitcher>(FindObjectsSortMode.None) : new WeaponSwitcher[0])
                switcher.RefreshInHandOffset();
        }

        private static void DrawOther(WeaponModel model)
        {
            var so = new SerializedObject(model);
            EditorGUILayout.PropertyField(so.FindProperty("audioSource"));
            EditorGUILayout.PropertyField(so.FindProperty("boltTravel"));
            EditorGUILayout.PropertyField(so.FindProperty("boltBackTime"));
            EditorGUILayout.PropertyField(so.FindProperty("boltReturnTime"));
            if (so.ApplyModifiedProperties())
                SaveIfAsset(model);
        }

        private void AddOptic(WeaponModel model, Transform root, string opticName, bool ownPose = false)
        {
            var sight = new GameObject($"{opticName}_Sight");
            Undo.RegisterCreatedObjectUndo(sight, "Add optic");
            sight.transform.SetParent(root, false);
            Bounds bounds = root.GetComponentsInChildren<Renderer>(true).Select(r => r.bounds).DefaultIfEmpty(new Bounds(root.position, Vector3.zero))
                .Aggregate((a, b) => { a.Encapsulate(b); return a; });
            sight.transform.position = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            sight.transform.rotation = model.transform.rotation;
            var point = sight.AddComponent<WeaponSightPoint>();

            var so = new SerializedObject(model);
            SerializedProperty optics = so.FindProperty("optics");
            optics.arraySize++;
            SerializedProperty added = optics.GetArrayElementAtIndex(optics.arraySize - 1);
            added.FindPropertyRelative("name").stringValue = opticName;
            added.FindPropertyRelative("root").objectReferenceValue = root;
            added.FindPropertyRelative("sight").objectReferenceValue = point;
            added.FindPropertyRelative("setPose").boolValue = ownPose;
            added.FindPropertyRelative("position").vector3Value = root.localPosition;
            added.FindPropertyRelative("rotation").vector3Value = root.localEulerAngles;
            added.FindPropertyRelative("aimRotation").vector3Value = Vector3.zero;
            so.ApplyModifiedProperties();

            _handles.Optic = opticName;
            _handles.Selected = WeaponModelHandles.SightKey;
            editSection = EditSection.Optics; // next step: move the sight
            SceneView.RepaintAll();
        }

        /// <summary>Shows only <paramref name="opticName"/>, posed as when fitted (the game does the same at runtime, so this is only for looking).</summary>
        private static void FitOptic(WeaponModel model, string opticName)
        {
            WeaponModel.Optic chosen = model.Optics.FirstOrDefault(o => o.name == opticName) ?? model.Optics.FirstOrDefault();
            foreach (WeaponModel.Optic optic in model.Optics)
            {
                if (optic.root == null)
                    continue;
                Undo.RecordObject(optic.root.gameObject, "Fit optic");
                optic.root.gameObject.SetActive(optic == chosen);
            }

            if (chosen?.root != null && chosen.setPose)
            {
                Undo.RecordObject(chosen.root, "Fit optic");
                chosen.root.SetLocalPositionAndRotation(chosen.position, Quaternion.Euler(chosen.rotation));
            }
        }

        // --- Creating -----------------------------------------------------------------------------

        private void Create(string folder)
        {
            EnsureFolder(folder);
            string prefabPath = $"{folder}/{newName}.prefab";

            var root = new GameObject(newName);
            GameObject prefab;
            try
            {
                var meshObject = PrefabUtility.InstantiatePrefab(mesh, root.transform) as GameObject;
                if (meshObject == null)
                    meshObject = Instantiate(mesh, root.transform);
                meshObject.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                var audio = root.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;

                var model = root.AddComponent<WeaponModel>();
                foreach (WeaponModelHandles.Point point in WeaponModelHandles.Points.Where(p => p.Creatable))
                {
                    var go = new GameObject(point.ObjectName);
                    go.transform.SetParent(root.transform, false);
                    if (TemplatePose(point.Key, out Vector3 position, out Quaternion rotation))
                        go.transform.SetLocalPositionAndRotation(position, rotation);
                    else
                        go.transform.localPosition = WeaponModelHandles.DefaultLocalPosition(model, point.Key);
                    if (point.Key == WeaponModelHandles.SightKey)
                        go.AddComponent<WeaponSightPoint>();
                    _handles.Assign(model, point.Key, go.transform);
                }

                FillFinishSlots(model, false);
                model.ApplyFinish(finish);

                var so = new SerializedObject(model);
                so.FindProperty("audioSource").objectReferenceValue = audio;
                so.FindProperty("meshRoot").objectReferenceValue = meshObject.transform;
                if (templateModel != null)
                {
                    var template = new SerializedObject(templateModel);
                    foreach (string field in new[] { "inHandOffset", "inHandRotation", "holsterPosition", "holsterRotation" })
                        so.FindProperty(field).vector3Value = template.FindProperty(field).vector3Value;
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                DestroyImmediate(root);
            }

            if (prefab == null)
            {
                Debug.LogError($"Weapon Creator: couldn't save {prefabPath}.");
                return;
            }

            if (createArchetype)
            {
                WeaponArchetype archetype = CreateArchetype($"{folder}/{newName}.asset", prefab.GetComponent<WeaponModel>(), newName);
                if (listInGame)
                    WeaponCatalogs.SetListed(archetype, true);
            }

            AssetDatabase.SaveAssets();
            _modelPrefabs = null;
            _users.Clear();
            tab = Tab.Edit;
            editTarget = prefab;
            _handles.Selected = null;
            _handles.Optic = null;
            AssetDatabase.OpenAsset(prefab);
            Debug.Log($"Weapon Creator: made {prefabPath}. Drag its sockets into place, then add its weapon type to a pawn's starting weapons (or a loadout) to carry it.", prefab);
        }

        /// <summary>
        /// Copies <paramref name="source"/>'s prefab into <paramref name="folder"/> as <see cref="newName"/>,
        /// then each of its weapon types, pointed at the new prefab with a fresh id and the picked class.
        /// </summary>
        private void CreateCopy(string folder, WeaponModel source, List<WeaponArchetype> sourceTypes)
        {
            EnsureFolder(folder);
            string prefabPath = $"{folder}/{newName}.prefab";
            if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), prefabPath))
            {
                Debug.LogError($"Weapon Creator: couldn't copy {source.name} to {prefabPath}.");
                return;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var model = prefab.GetComponent<WeaponModel>();

            foreach (WeaponArchetype sourceType in sourceTypes)
            {
                // One type: same name as the gun. Several: the source gun's name swapped for the new one.
                string assetName = sourceTypes.Count == 1 ? newName
                    : sourceType.name.Contains(source.name) ? sourceType.name.Replace(source.name, newName)
                    : $"{newName}_{sourceType.name}";
                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{assetName}.asset");
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(sourceType), path))
                {
                    Debug.LogError($"Weapon Creator: couldn't copy {sourceType.name} to {path}.");
                    continue;
                }

                var copy = AssetDatabase.LoadAssetAtPath<WeaponArchetype>(path);
                var so = new SerializedObject(copy);
                so.FindProperty("id").stringValue = "";
                so.FindProperty("displayName").stringValue = Path.GetFileNameWithoutExtension(path).Replace('_', ' ');
                so.FindProperty("model").objectReferenceValue = model;
                if (weaponClass != null)
                    so.FindProperty("weaponClass").objectReferenceValue = weaponClass;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(copy);
                if (listInGame)
                    WeaponCatalogs.SetListed(copy, true);
            }

            AssetDatabase.SaveAssets();
            _modelPrefabs = null;
            _users.Clear();
            tab = Tab.Edit;
            editTarget = prefab;
            _handles.Selected = null;
            _handles.Optic = null;
            AssetDatabase.OpenAsset(prefab);
            Debug.Log($"Weapon Creator: made {prefabPath} as a copy of {source.name}. Swap its mesh in the Edit tab if it needs new art.", prefab);
        }

        /// <summary>A point's pose on the template gun, relative to its root.</summary>
        private bool TemplatePose(string key, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            Transform t = templateModel != null ? WeaponModelHandles.Resolve(templateModel, key, null) : null;
            if (t == null)
                return false;

            Transform root = templateModel.transform;
            position = root.InverseTransformPoint(t.position);
            rotation = Quaternion.Inverse(root.rotation) * t.rotation;
            return true;
        }

        private WeaponArchetype CreateArchetype(string path, WeaponModel model, string assetName)
        {
            WeaponArchetype archetype = templateArchetype != null ? Instantiate(templateArchetype) : CreateInstance<WeaponArchetype>();
            var so = new SerializedObject(archetype);
            so.FindProperty("id").stringValue = "";
            so.FindProperty("displayName").stringValue = assetName.Replace('_', ' ');
            so.FindProperty("model").objectReferenceValue = model;
            so.FindProperty("optic").stringValue = "";
            so.FindProperty("overrideInHandOffset").boolValue = false;
            so.FindProperty("finish").objectReferenceValue = null;
            if (audioProfile != null)
                so.FindProperty("audioProfile").objectReferenceValue = audioProfile;
            if (vfxProfile != null)
                so.FindProperty("vfxProfile").objectReferenceValue = vfxProfile;
            if (weaponClass != null)
                so.FindProperty("weaponClass").objectReferenceValue = weaponClass;
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(archetype, path);
            return archetype;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // --- Scene --------------------------------------------------------------------------------

        private void OnSceneGUI(SceneView view)
        {
            WeaponModel model = StageModel();
            if (model != null)
                _handles.SceneGUI(model, new[] { model });

            // Once on, the VFX preview keeps playing on the open gun whichever Edit sub tab is shown.
            bool previewing = tab == Tab.Edit && model != null && editTarget != null &&
                              AssetDatabase.GetAssetPath(editTarget) == PrefabStageUtility.GetCurrentPrefabStage()?.assetPath;
            SyncGunVfx(_vfx, previewing && vfxPreviewOn, vfxShown, previewing ? PreviewedArchetype(editTarget.GetComponent<WeaponModel>()) : null, model);
        }
    }
}
