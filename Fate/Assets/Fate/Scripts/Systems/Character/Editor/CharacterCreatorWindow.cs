using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.Game;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Makes and tunes character pawns. Create tab: a new pawn from a template (see the Create
    /// part). Edit tab: one place to tune a character pawn's body - where the gun sits in the hand,
    /// the holstered weapon mounts, the camera anchors and the collider - stored in its
    /// <see cref="CharacterBodyProfile"/>, plus its weapons' handling.
    ///
    /// In Play mode it follows the local player's pawn (or the selected one) and edits apply live,
    /// with animation, IK and aiming running; because the profile is an asset, they're kept when Play
    /// mode stops. A snapshot is taken when you first touch a profile each play session, so
    /// accidental changes can be reverted. Outside Play mode it edits the open pawn prefab, with an
    /// optional weapon preview (pose + guns in hand and on mounts).
    /// </summary>
    public partial class CharacterCreatorWindow : EditorWindow
    {
        private const string ProfilesFolder = "Assets/Fate/Assets/Characters/Profiles";

        private static readonly Dictionary<int, string> s_snapshots = new();

        private readonly WeaponTuningPreview _preview = new();
        private GameObject _pinned;
        private Pawn[] _pawnPrefabs;
        private GameObject _pawn;
        private CharacterBodyProfileApplier _applier;
        private SerializedObject _profileSo;
        private SerializedObject _weaponSo;
        private WeaponArchetype _weaponPinned;
        private const int NoHandle = -1, RightHandHandle = -2, LeftHandHandle = -3, ColliderHandle = -4, InHandHandle = -5, HolsterHandle = -6, AdsHandle = -7;
        private int _handleId = NoHandle;
        private readonly WeaponModelHandles _modelHandles = new();
        private WeaponArchetype _modelArchetype;
        private WeaponCarrier _modelCarrier;

        /// <summary>
        /// The active body / placement handle. Picking one drops the weapon-point handle (and vice
        /// versa) and switches to the tab that owns it, so the active handle's values are always
        /// the ones on screen.
        /// </summary>
        private int _handle
        {
            get => _handleId;
            set
            {
                _handleId = value;
                if (value == NoHandle)
                    return;
                _modelHandles.Selected = null;
                ShowTab(OwnerOf(value));
            }
        }

        private static Section OwnerOf(int handle) => handle switch
        {
            ColliderHandle => Section.Collider,
            RightHandHandle or LeftHandHandle => Section.HandsOnGrips,
            InHandHandle or HolsterHandle or AdsHandle => Section.WeaponPreview,
            _ => Section.Sockets,
        };

        /// <summary>Switches the Edit tab's sub tab (without dropping the handle, unlike clicking a tab).</summary>
        private void ShowTab(Section owner)
        {
            if (owner == Section.WeaponPreview)
                showModelTuning = true; // its handles' values live in Model tuning
            if (section == owner)
                return;
            section = owner;
            GUIUtility.keyboardControl = 0;
            Repaint();
        }
        private Vector2 _scroll;

        private enum Tab { Create, Edit }

        private static readonly string[] TabNames = { "Create", "Edit" };

        [SerializeField] private Tab tab = Tab.Edit;

        /// <summary>Sub tabs of the Edit tab, under the always-visible pawn / profile header.</summary>
        private enum Section { Sockets, HandsOnGrips, Collider, WeaponPreview, Inventory }

        private static readonly string[] SectionNames = { "Sockets", "Hands on Grips", "Collider", "Weapon Preview", "Inventory" };

        [SerializeField] private Section section = Section.Sockets;

        /// <summary>
        /// Whether the edit-mode weapon preview should run. Only its own toggle changes it: switching
        /// tabs, pawns or recompiling leaves it alone (the preview is restarted to match).
        /// </summary>
        [SerializeField] private bool previewOn;

        // What each sub tab draws in the Scene view (dots, gizmos and its handle). Hidden ones draw
        // nothing, so the viewport only shows what you're working on. All shown (and the preview
        // off) whenever the window opens - a new window, or the first time after Unity starts -
        // but kept through recompiles and tab switches.
        [SerializeField] private bool showSockets = true;
        [SerializeField] private bool showHands = true;
        [SerializeField] private bool showCollider = true;
        [SerializeField] private bool showWeapon = true;

        /// <summary>Edit mode: the starting weapon (index into the carrier's list) shown and tuned.</summary>
        [SerializeField] private int weaponIndex;

        /// <summary>Edit mode: show the picked weapon on its mount (nothing in hand) instead of in hand.</summary>
        [SerializeField] private bool weaponHolstered;

        /// <summary>Edit mode: show the gun in hand aimed down its sight.</summary>
        [SerializeField] private bool previewAds;

        // The weapon tuning sections start closed so values are only changed on purpose.
        [SerializeField] private bool showModelTuning;
        [SerializeField] private bool showHandlingTuning;

        /// <summary>The socket shown in the dropdown. Follows the active Scene-view handle.</summary>
        private int _pointShown;

        [MenuItem("Fate/Tools/Character Creator", priority = 200)]
        private static void Open() => GetWindow<CharacterCreatorWindow>("Character Creator");

        private const string OpenedThisSessionKey = "Fate.CharacterCreator.Opened";

        private void OnEnable()
        {
            // A docked window restored when Unity starts keeps its old values; reset them once per
            // editor session (SessionState survives recompiles but not a restart).
            if (!SessionState.GetBool(OpenedThisSessionKey, false))
            {
                SessionState.SetBool(OpenedThisSessionKey, true);
                showSockets = showHands = showCollider = showWeapon = true;
                previewOn = false;
                previewAds = false;
                vfxPreviewOn = false;
                showModelTuning = showHandlingTuning = false;
            }

            SceneView.duringSceneGui += OnSceneGUI;
            Selection.selectionChanged += Repaint;
            EditorApplication.playModeStateChanged += HandlePlayMode;
            EditorApplication.projectChanged += ForgetPawnPrefabs;
            _modelHandles.Picked += HandleModelPointPicked;
        }

        private void HandleModelPointPicked()
        {
            _handleId = NoHandle;
            if (_modelHandles.Selected != null)
                ShowTab(Section.WeaponPreview);
            Repaint();
        }

        private void ForgetPawnPrefabs()
        {
            _pawnPrefabs = null;
            ForgetInventoryAssets();
            s_modelUsers.Clear();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Selection.selectionChanged -= Repaint;
            EditorApplication.playModeStateChanged -= HandlePlayMode;
            EditorApplication.projectChanged -= ForgetPawnPrefabs;
            _modelHandles.Picked -= HandleModelPointPicked;
            _modelHandles.FlushSaves();
            _vfx.Clear();
            _preview.Stop();
        }

        // Keeps the numbers current while the character moves in Play mode.
        private void OnInspectorUpdate() => Repaint();

        private static void HandlePlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
                s_snapshots.Clear();
        }

        // --- Target -------------------------------------------------------------------------------

        private GameObject FindPawn()
        {
            // A live pawn picked from the list wins while it exists.
            if (Application.isPlaying && _pinned != null)
                return _pinned;

            // Outside Play mode the open pawn prefab (e.g. picked from the list) wins over the selection.
            PrefabStage openStage = !Application.isPlaying ? PrefabStageUtility.GetCurrentPrefabStage() : null;
            if (openStage != null && openStage.prefabContentsRoot.GetComponent<Pawn>() != null &&
                openStage.prefabContentsRoot.GetComponentInChildren<CharacterMotor>(true) != null)
                return openStage.prefabContentsRoot;

            Pawn selected = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<Pawn>() : null;
            if (selected != null && selected.GetComponentInChildren<CharacterMotor>(true) != null)
                return selected.gameObject;

            if (Application.isPlaying)
            {
                // The local player's pawn owns the camera that's rendering.
                Pawn viewing = Camera.main != null ? Camera.main.GetComponentInParent<Pawn>() : null;
                if (viewing != null)
                    return viewing.gameObject;
                return null;
            }

            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.prefabContentsRoot.GetComponent<Pawn>() != null ? stage.prefabContentsRoot : null;
        }

        // --- GUI ----------------------------------------------------------------------------------

        private void OnGUI()
        {
            if (tab == Tab.Edit)
                HandleFocusKey(SceneView.lastActiveSceneView);

            tab = (Tab)EditorTabs.Main((int)tab, TabNames);
            if (tab == Tab.Create)
            {
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                DrawCreate();
                EditorGUILayout.EndScrollView();
                return;
            }

            DrawEdit();
        }

        private void DrawEdit()
        {
            DrawPawnPicker();
            GameObject pawn = FindPawn();
            if (pawn != _pawn)
            {
                _pawn = pawn;
                _handle = -1;
                _preview.Stop();
            }

            _applier = _pawn != null ? _pawn.GetComponent<CharacterBodyProfileApplier>() : null;

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField(Application.isPlaying ? "Pawn (live)" : "Pawn", _pawn, typeof(GameObject), true);

            if (_pawn == null)
            {
                EditorGUILayout.HelpBox("Pick a pawn above, enter Play mode (follows your pawn), select a pawn, or make one in the Create tab.", MessageType.Info);
                return;
            }

            if (PrefabUtility.IsPartOfPrefabAsset(_pawn))
            {
                EditorGUILayout.HelpBox("This is the prefab asset - open it to tune.", MessageType.Info);
                if (GUILayout.Button("Open Prefab"))
                    AssetDatabase.OpenAsset(_pawn);
                return;
            }

            if (_applier == null || _applier.Profile == null)
            {
                DrawCreateProfile();
                return;
            }

            CharacterBodyProfile profile = _applier.Profile;
            if (_profileSo == null || _profileSo.targetObject != profile)
                _profileSo = new SerializedObject(profile);

            if (Application.isPlaying && !s_snapshots.ContainsKey(profile.GetInstanceID()))
                s_snapshots[profile.GetInstanceID()] = EditorJsonUtility.ToJson(profile);

            DrawProfileHeader(profile);
            SyncPreview();

            EditorGUILayout.Space(4f);
            var picked = (Section)EditorTabs.Sub((int)section, SectionNames);
            if (picked != section)
            {
                section = picked;
                _handle = NoHandle; // a handle from another tab would have no controls here
                _modelHandles.Selected = null;
                SceneView.RepaintAll();
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            switch (section)
            {
                case Section.Sockets:
                    showSockets = DrawShowToggle(Section.Sockets, showSockets, "Socket dots and handles");
                    DrawProfileSection(profile, DrawSockets);
                    break;
                case Section.HandsOnGrips:
                    showHands = DrawShowToggle(Section.HandsOnGrips, showHands, "Hand dots and handles on the gun in hand");
                    DrawProfileSection(profile, () => DrawHandGrips(profile));
                    break;
                case Section.Collider:
                    showCollider = DrawShowToggle(Section.Collider, showCollider, "Collider capsule and handles");
                    DrawProfileSection(profile, DrawCollider);
                    break;
                case Section.Inventory:
                    DrawInventoryBar();
                    DrawInventory();
                    break;
                case Section.WeaponPreview:
                    showWeapon = DrawShowToggle(Section.WeaponPreview, showWeapon, "Weapon sockets, in-hand and holster handles (not the preview guns)");
                    DrawPreview();
                    DrawWeapon();
                    break;
            }

            EditorGUILayout.EndScrollView();
        }

        /// <summary>The tab's Scene view show / hide switch. Returns the new value.</summary>
        private bool DrawShowToggle(Section tab, bool shown, string what)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent($"Scene view: {what}", $"Scene view: {what}. Show or hide what this tab draws in the Scene view. Each tab remembers its own."), EditorStyles.miniLabel, GUILayout.MinWidth(0f));
                string focusTip = tab == Section.Collider
                    ? "Frame the Scene view on the collider."
                    : "Frame the Scene view on this tab's active handle (or all of this tab's points). F in the Scene view frames the active handle too.";
                using (new EditorGUI.DisabledScope(!CanDiscard(tab)))
                {
                    if (GUILayout.Button(new GUIContent("Discard", DiscardTooltip(tab)), EditorStyles.miniButtonLeft, GUILayout.Width(56f)))
                    {
                        Discard(tab);
                        GUIUtility.ExitGUI();
                    }
                }

                if (GUILayout.Button(new GUIContent("Focus", focusTip), EditorStyles.miniButtonMid, GUILayout.Width(50f)))
                    FocusTab(tab);
                bool picked = GUILayout.Toggle(shown, shown ? "Shown" : "Hidden", EditorStyles.miniButtonRight, GUILayout.Width(60f));
                if (picked != shown)
                    SceneView.RepaintAll();
                return picked;
            }
        }

        /// <summary>The Inventory tab's bar: just Discard (it draws nothing in the Scene view).</summary>
        private void DrawInventoryBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!CanDiscardInventory()))
                {
                    if (GUILayout.Button(new GUIContent("Discard", "Put the starting guns and grenades back to the pawn prefab's last save."), EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        DiscardInventory();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }

        /// <summary>Play mode: puts <paramref name="tuned"/> in hand, or (holstered) another carried weapon so it hangs on its mount.</summary>
        private static void EquipForTuning(WeaponSwitcher switcher, CarriedWeapon[] carried, CarriedWeapon tuned, bool holstered)
        {
            CarriedWeapon target = holstered ? carried.FirstOrDefault(c => c != tuned) : tuned;
            if (target != null && target != switcher.Current)
                switcher.Equip(target);
        }

        private void ViewFromEye()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null || !_preview.TryGetEye(out Vector3 position, out Quaternion rotation))
                return;
            var eye = new GameObject("[View From Eye]") { hideFlags = HideFlags.HideAndDontSave };
            eye.transform.SetPositionAndRotation(position, rotation);
            view.AlignViewToObject(eye.transform);
            DestroyImmediate(eye);
            view.Repaint();
        }

        /// <summary>Keeps the edit-mode preview running or stopped to match <see cref="previewOn"/>, whichever tab is shown.</summary>
        private void SyncPreview()
        {
            if (Application.isPlaying)
                return;

            var carrier = _pawn.GetComponentInChildren<WeaponCarrier>(true);
            if (carrier == null || !_preview.Bind(carrier))
                return;

            if (previewOn && !_preview.Running)
                _preview.Start();
            else if (!previewOn && _preview.Running)
                _preview.Stop();
        }

        private void SetPreview(bool on)
        {
            previewOn = on;
            SyncPreview();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Choose the pawn to tune: live character pawns in Play mode (yours marked), otherwise the
        /// character pawn prefabs under Resources/Pawns (picking one opens it). Auto follows the
        /// selection / your pawn / the open prefab.
        /// </summary>
        private void DrawPawnPicker()
        {
            if (Application.isPlaying)
            {
                Pawn[] live = FindObjectsByType<Pawn>(FindObjectsSortMode.None)
                    .Where(p => p.GetComponentInChildren<CharacterMotor>(true) != null)
                    .OrderBy(p => p.name)
                    .ToArray();
                Pawn yours = Camera.main != null ? Camera.main.GetComponentInParent<Pawn>() : null;

                string[] options = new[] { "Auto (selection, else your pawn)" }
                    .Concat(live.Select(p => p == yours ? $"{p.name} (you)" : p.name))
                    .ToArray();
                int current = _pinned != null ? System.Array.FindIndex(live, p => p.gameObject == _pinned) + 1 : 0;
                int picked = EditorGUILayout.Popup("Tune", Mathf.Max(0, current), options);
                if (picked != current)
                    _pinned = picked > 0 ? live[picked - 1].gameObject : null;
                return;
            }

            _pinned = null;
            if (_pawnPrefabs is not { Length: > 0 })
                _pawnPrefabs = Resources.LoadAll<Pawn>(PawnCatalog.ResourcesFolder)
                .Where(p => p.GetComponentInChildren<CharacterMotor>(true) != null)
                .OrderBy(p => p.name)
                .ToArray();

            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            string openPath = stage != null ? stage.assetPath : null;
            string[] prefabOptions = new[] { "Auto (open prefab or selection)" }
                .Concat(_pawnPrefabs.Select(p => $"{PawnCatalog.GetDisplayName(p, p.name)}  ({p.name})"))
                .ToArray();
            int open = System.Array.FindIndex(_pawnPrefabs, p => AssetDatabase.GetAssetPath(p) == openPath) + 1;

            using (new EditorGUILayout.HorizontalScope())
            {
                int choice = EditorGUILayout.Popup(new GUIContent("Tune", "Character pawn prefabs under Resources/Pawns. Picking one opens it."), open, prefabOptions);
                if (choice != open && choice > 0)
                    AssetDatabase.OpenAsset(_pawnPrefabs[choice - 1].gameObject);

                if (GUILayout.Button(new GUIContent("↻", "Refresh the list"), GUILayout.Width(24f)))
                    _pawnPrefabs = null;
            }
        }

        private void DrawCreateProfile()
        {
            EditorGUILayout.HelpBox("This pawn has no body profile yet. Creating one captures where its hand slot, mounts and camera anchors sit now, and its collider size.", MessageType.Info);

            if (Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Stop Play mode and open the pawn prefab to create one.", MessageType.None);
                return;
            }

            if (GUILayout.Button("Create Body Profile From This Pawn", GUILayout.Height(26f)))
                CreateProfile(_pawn);
        }

        private void DrawProfileHeader(CharacterBodyProfile profile)
        {
            EditorGUI.BeginChangeCheck();
            var picked = (CharacterBodyProfile)EditorGUILayout.ObjectField("Body profile", profile, typeof(CharacterBodyProfile), false);
            if (EditorGUI.EndChangeCheck() && picked != null)
                AssignProfile(picked);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (Application.isPlaying)
                {
                    bool hasSnapshot = s_snapshots.ContainsKey(profile.GetInstanceID());
                    using (new EditorGUI.DisabledScope(!hasSnapshot))
                    {
                        if (GUILayout.Button(new GUIContent("Revert", "Back to the values when you started tuning this play session.")))
                            Revert(profile);
                    }

                    if (GUILayout.Button(new GUIContent("Snapshot", "Make the current values the ones Revert goes back to.")))
                        s_snapshots[profile.GetInstanceID()] = EditorJsonUtility.ToJson(profile);
                }

                if (GUILayout.Button(new GUIContent("Save As New…", "Copy the current values into a new profile and use it on this pawn.")))
                    SaveAsNew(profile);
            }

            if (Application.isPlaying)
                EditorGUILayout.HelpBox("Live: changes are kept after Play mode stops. Every pawn using this profile is affected.", MessageType.None);
        }

        /// <summary>Draws one profile tab, applying and pushing its changes live.</summary>
        private void DrawProfileSection(CharacterBodyProfile profile, System.Action draw)
        {
            _profileSo.Update();
            EditorGUI.BeginChangeCheck();
            draw();
            if (EditorGUI.EndChangeCheck())
            {
                _profileSo.ApplyModifiedProperties();
                Changed(profile);
            }
        }

        private void DrawSockets()
        {
            EditorGUILayout.LabelField("Scene view: click a dot (or Handle here) to drag it with the Move or Rotate tool.", EditorStyles.miniLabel);
            DrawSocket();
        }

        private void DrawCollider()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Collider", EditorStyles.boldLabel);
                bool colliderHandle = GUILayout.Toggle(_handle == ColliderHandle, "Handle", EditorStyles.miniButton, GUILayout.Width(60f));
                if (colliderHandle != (_handle == ColliderHandle))
                {
                    _handle = colliderHandle ? ColliderHandle : NoHandle;
                    SceneView.RepaintAll();
                }
            }

            EditorGUILayout.PropertyField(_profileSo.FindProperty("colliderHeight"), new GUIContent("Height"));
            EditorGUILayout.PropertyField(_profileSo.FindProperty("colliderRadius"), new GUIContent("Radius"));
            EditorGUILayout.PropertyField(_profileSo.FindProperty("crouchColliderHeight"), new GUIContent("Crouch height"));
        }

        /// <summary>
        /// One socket at a time, picked from a dropdown (unbound ones marked). Picking one
        /// also makes it the Scene-view handle, and clicking a dot in the Scene view shows it here.
        /// </summary>
        private void DrawSocket()
        {
            SerializedProperty points = _profileSo.FindProperty("sockets");
            if (points.arraySize == 0)
            {
                EditorGUILayout.HelpBox("This profile has no sockets.", MessageType.None);
                return;
            }

            if (_handle >= 0 && _handle < points.arraySize)
                _pointShown = _handle;
            _pointShown = Mathf.Clamp(_pointShown, 0, points.arraySize - 1);

            var names = new string[points.arraySize];
            for (int i = 0; i < names.Length; i++)
            {
                string pointName = points.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue;
                Transform t = _applier.Find(pointName);
                names[i] = t != null ? Label(t, pointName) : $"{pointName}  (not bound!)";
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                SerializedProperty point = points.GetArrayElementAtIndex(_pointShown);
                string shownName = point.FindPropertyRelative("name").stringValue;
                Transform bound = _applier.Find(shownName);

                using (new EditorGUILayout.HorizontalScope())
                {
                    int picked = EditorGUILayout.Popup(new GUIContent("Point", "Pick a socket to tune; it becomes the Scene-view handle."), _pointShown, names);
                    if (picked != _pointShown)
                    {
                        _pointShown = picked;
                        _handle = picked;
                        SceneView.RepaintAll();
                        GUIUtility.keyboardControl = 0;
                    }

                    bool handle = GUILayout.Toggle(_handle == _pointShown, "Handle", EditorStyles.miniButtonLeft, GUILayout.Width(60f));
                    if (handle != (_handle == _pointShown))
                    {
                        _handle = handle ? _pointShown : NoHandle;
                        SceneView.RepaintAll();
                    }

                    using (new EditorGUI.DisabledScope(bound == null))
                    {
                        if (GUILayout.Button("Select", EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                            Selection.activeTransform = bound;
                    }
                }

                if (bound == null)
                    EditorGUILayout.HelpBox($"'{shownName}' isn't bound on this pawn.", MessageType.Warning);

                EditorGUILayout.PropertyField(point.FindPropertyRelative("bone"));
                EditorGUILayout.PropertyField(point.FindPropertyRelative("position"));
                EditorGUILayout.PropertyField(point.FindPropertyRelative("rotation"));
            }
        }

        // --- Weapon -------------------------------------------------------------------------------

        /// <summary>
        /// Tunes the weapon in hand (or a picked one): reload, swap speed (with a seconds readout
        /// against its reload), recoil and firing. Edits the archetype asset - every weapon of that
        /// type - and pushes them to spawned weapons so they show live.
        /// </summary>
        private void DrawWeapon()
        {
            _modelArchetype = null;
            var carrier = _pawn.GetComponentInChildren<WeaponCarrier>(true);
            if (carrier == null)
                return;
            carrier.TryGetComponent(out WeaponSwitcher switcher);

            WeaponArchetype archetype;
            if (Application.isPlaying)
            {
                // Play mode: picking a weapon equips it on the live pawn, so what you tune is what
                // you hold (Holstered: equips another one, so the picked one hangs on its mount).
                CarriedWeapon[] carried = carrier.Carried.Where(c => c.Archetype != null).ToArray();
                if (carried.Length == 0)
                    return;

                bool canEquip = switcher != null && !switcher.DrivenExternally;
                // In hand: follow what the pawn holds (also when the player swaps in game), except mid-swap.
                CarriedWeapon tuned = !weaponHolstered && switcher != null && switcher.Current != null && !switcher.IsSwitching
                    ? switcher.Current
                    : carried.FirstOrDefault(c => c.Archetype == _weaponPinned) ?? switcher?.Current ?? carried[0];
                int index = Mathf.Max(0, System.Array.IndexOf(carried, tuned));

                EditorGUILayout.Space();
                string[] names = carried.Select((c, i) => $"{i + 1}. {c.Archetype.DisplayName}{(switcher != null && c == switcher.Current ? "  (in hand)" : "")}").ToArray();
                int picked = EditorGUILayout.Popup(new GUIContent("Weapon", canEquip ? "Picking one equips it on this pawn, and it's the one tuned below." : "Another player's copy: tuned here, but can't be equipped from the editor."), index, names);
                bool holstered = EditorTabs.Choice("Shown", weaponHolstered ? 1 : 0, new[] { "In hand", "Holstered" }) == 1;
                if (picked != index || holstered != weaponHolstered)
                {
                    tuned = carried[picked];
                    weaponHolstered = holstered;
                    if (canEquip)
                        EquipForTuning(switcher, carried, tuned, holstered);
                }

                _weaponPinned = tuned.Archetype;
                archetype = tuned.Archetype;
                if (!canEquip)
                    EditorGUILayout.LabelField("Another player's copy - it can't be equipped from here.", EditorStyles.miniLabel);
                else if (holstered && carried.Length < 2)
                    EditorGUILayout.LabelField("Only one weapon carried - it can't be holstered while another is in hand.", EditorStyles.miniLabel);
            }
            else
            {
                // Edit mode: the weapon picked in the preview above is the one tuned.
                archetype = weaponIndex >= 0 && weaponIndex < _preview.Weapons.Length ? _preview.Weapons[weaponIndex] : null;
                if (archetype == null)
                    return;
                EditorGUILayout.Space();
            }

            if (_weaponSo == null || _weaponSo.targetObject != archetype)
                _weaponSo = new SerializedObject(archetype);

            if (Application.isPlaying && !s_snapshots.ContainsKey(archetype.GetInstanceID()))
                s_snapshots[archetype.GetInstanceID()] = EditorJsonUtility.ToJson(archetype);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select Asset", EditorStyles.miniButton))
                    Selection.activeObject = archetype;
                if (Application.isPlaying)
                {
                    if (GUILayout.Button(new GUIContent("Revert", "Back to this weapon's values when you started tuning this play session."), EditorStyles.miniButton))
                        RevertWeapon(archetype);
                    if (GUILayout.Button(new GUIContent("Snapshot", "Make the current values the ones Revert goes back to."), EditorStyles.miniButton))
                        s_snapshots[archetype.GetInstanceID()] = EditorJsonUtility.ToJson(archetype);
                }
            }

            showModelTuning = EditorGUILayout.Foldout(showModelTuning, new GUIContent("Model tuning", "In-hand offset, holster pose and the gun's sockets. Changes the gun's prefab. Its Scene view handles only show while this is open."), true, EditorStyles.foldoutHeader);
            if (showModelTuning)
                DrawWeaponModel(archetype, carrier, switcher);

            DrawVfxPreview(archetype, carrier, switcher);

            showHandlingTuning = EditorGUILayout.Foldout(showHandlingTuning, new GUIContent("Handling tuning", "Reload, swap, recoil and firing. Changes the weapon type's asset."), true, EditorStyles.foldoutHeader);
            if (!showHandlingTuning)
                return;

            EditorGUILayout.LabelField("Changes the weapon type's asset (every weapon of this type) and are kept after Play mode.", EditorStyles.miniLabel);

            _weaponSo.Update();
            SerializedProperty stats = _weaponSo.FindProperty("baseStats");
            EditorGUI.BeginChangeCheck();

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Reload", EditorStyles.boldLabel);
                SerializedProperty oneAtATime = stats.FindPropertyRelative("loadOneAtATime");
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("magazineSize"));
                EditorGUILayout.PropertyField(oneAtATime);
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("reloadTime"), new GUIContent(oneAtATime.boolValue ? "Get in + out time" : "Reload time (empty)"));
                if (oneAtATime.boolValue)
                    EditorGUILayout.PropertyField(stats.FindPropertyRelative("roundLoadTime"));
                else
                    EditorGUILayout.PropertyField(stats.FindPropertyRelative("tacticalReloadTime"), new GUIContent("Reload time (rounds left)"));
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("reloadCommitPoint"));
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Swap", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("switchSpeed"));
                DrawSwapReadout(archetype, stats, switcher);
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Recoil", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("recoil"), true);
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Firing", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("fireMode"));
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("fireInterval"));
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("spread"));
                EditorGUILayout.PropertyField(stats.FindPropertyRelative("aimedSpreadMultiplier"));
            }

            if (EditorGUI.EndChangeCheck())
            {
                _weaponSo.ApplyModifiedProperties();
                PushWeaponLive(archetype);
            }
        }

        /// <summary>Seconds this weapon's put-away and draw take at its switch speed, against its fastest reload.</summary>
        private static void DrawSwapReadout(WeaponArchetype archetype, SerializedProperty stats, WeaponSwitcher switcher)
        {
            WeaponMount mount = archetype.Class != null && archetype.Class.PreferredMounts is { Length: > 0 } mounts ? mounts[0] : null;
            var animator = switcher != null ? new SerializedObject(switcher).FindProperty("animator").objectReferenceValue as Animator : null;
            var controller = animator != null ? animator.runtimeAnimatorController as AnimatorController : null;
            if (mount == null || controller == null)
                return;

            float speed = Mathf.Max(0.05f, stats.FindPropertyRelative("switchSpeed").floatValue);
            float? put = StateSeconds(controller, mount.PutAwayState);
            float? draw = StateSeconds(controller, mount.DrawState);
            if (put == null || draw == null)
                return;

            float swap = (put.Value + draw.Value) / speed;
            bool oneAtATime = stats.FindPropertyRelative("loadOneAtATime").boolValue;
            float reload = oneAtATime
                ? stats.FindPropertyRelative("reloadTime").floatValue + stats.FindPropertyRelative("roundLoadTime").floatValue
                : stats.FindPropertyRelative("tacticalReloadTime").floatValue;

            EditorGUILayout.LabelField($"Put away {put.Value / speed:0.00}s + draw {draw.Value / speed:0.00}s = swap {swap:0.00}s   (fastest reload {reload:0.00}s)", EditorStyles.miniLabel);
            if (swap >= reload)
                EditorGUILayout.HelpBox("Swapping this weapon is slower than reloading it - raise its switch speed.", MessageType.Warning);
        }

        /// <summary>Seconds a state takes at speed 1 of its speed parameter (clip length / state speed).</summary>
        private static float? StateSeconds(AnimatorController controller, string stateName)
        {
            if (string.IsNullOrEmpty(stateName))
                return null;

            foreach (AnimatorControllerLayer layer in controller.layers)
            {
                AnimatorState state = FindState(layer.stateMachine, stateName);
                if (state != null && state.motion is AnimationClip clip && Mathf.Abs(state.speed) > 0.001f)
                    return clip.length / Mathf.Abs(state.speed);
            }

            return null;
        }

        private static AnimatorState FindState(AnimatorStateMachine machine, string stateName)
        {
            foreach (ChildAnimatorState child in machine.states)
            {
                if (child.state.name == stateName)
                    return child.state;
            }

            foreach (ChildAnimatorStateMachine sub in machine.stateMachines)
            {
                AnimatorState found = FindState(sub.stateMachine, stateName);
                if (found != null)
                    return found;
            }

            return null;
        }

        /// <summary>Copies an archetype's edited stats onto every spawned weapon of that type (Play mode).</summary>
        private static void PushWeaponLive(WeaponArchetype archetype)
        {
            if (!Application.isPlaying)
                return;

            foreach (WeaponCarrier carrier in FindObjectsByType<WeaponCarrier>(FindObjectsSortMode.None))
            {
                foreach (CarriedWeapon carried in carrier.Carried)
                {
                    if (carried.Archetype == archetype)
                        carried.Instance.ApplyStats(archetype.BaseStats);
                }
            }
        }

        private static void RevertWeapon(WeaponArchetype archetype)
        {
            if (!s_snapshots.TryGetValue(archetype.GetInstanceID(), out string json))
                return;
            Undo.RecordObject(archetype, "Revert weapon");
            EditorJsonUtility.FromJsonOverwrite(json, archetype);
            EditorUtility.SetDirty(archetype);
            PushWeaponLive(archetype);
        }

        private void DrawHandGrips(CharacterBodyProfile profile)
        {
            EditorGUILayout.LabelField("Where each hand sits on a gun's grip, for this body - the same for every gun, so changing it moves the hands on all of them. To fit one gun, move that gun's Right / Left Grip sockets instead (Weapon Preview → Model tuning → Sockets). Handles show on the gun in hand (Play mode, or the weapon preview).", EditorStyles.wordWrappedMiniLabel);
            if (!Application.isPlaying && !_preview.Running)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Weapon preview is off - no gun to grip.", EditorStyles.miniLabel);
                    if (GUILayout.Button("Turn On", EditorStyles.miniButton, GUILayout.Width(60f)))
                        SetPreview(true);
                }
            }
            else if (!Application.isPlaying && weaponHolstered)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("The preview weapon is holstered - no gun to grip.", EditorStyles.miniLabel);
                    if (GUILayout.Button("In Hand", EditorStyles.miniButton, GUILayout.Width(60f)))
                    {
                        weaponHolstered = false;
                        _preview.InHand = weaponIndex;
                        SceneView.RepaintAll();
                    }
                }
            }

            SerializedProperty set = _profileSo.FindProperty("handGripsSet");
            if (!set.boolValue)
            {
                EditorGUILayout.HelpBox("This profile doesn't set hand offsets yet - the pawn's hand IK keeps its own.", MessageType.None);
                if (GUILayout.Button("Start From The Pawn's Current Hand Offsets"))
                {
                    CaptureHandGrips(profile);
                    _profileSo.Update();
                }

                return;
            }

            DrawHand("Right hand", "rightHandGrip", RightHandHandle);
            DrawHand("Left hand", "leftHandGrip", LeftHandHandle);
            DrawMoveHandsToGun(profile);
        }

        private void DrawHand(string label, string property, int handleId)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                    bool handle = GUILayout.Toggle(_handle == handleId, "Handle", EditorStyles.miniButton, GUILayout.Width(60f));
                    if (handle != (_handle == handleId))
                    {
                        _handle = handle ? handleId : NoHandle;
                        SceneView.RepaintAll();
                    }
                }

                SerializedProperty grip = _profileSo.FindProperty(property);
                EditorGUILayout.PropertyField(grip.FindPropertyRelative("position"));
                EditorGUILayout.PropertyField(grip.FindPropertyRelative("rotation"));
            }
        }

        private void CaptureHandGrips(CharacterBodyProfile profile)
        {
            Undo.RecordObject(profile, "Capture hand offsets");
            CharacterHandIK right = _applier.HandIK(HumanBodyBones.RightHand);
            CharacterHandIK left = _applier.HandIK(HumanBodyBones.LeftHand);
            if (right != null) profile.RightHandGrip = new CharacterBodyProfile.HandGrip { position = right.PositionOffset, rotation = right.RotationOffset };
            if (left != null) profile.LeftHandGrip = new CharacterBodyProfile.HandGrip { position = left.PositionOffset, rotation = left.RotationOffset };
            profile.HandGripsSet = true;
            EditorUtility.SetDirty(profile);
            Changed(profile);
        }

        /// <summary>The grip a hand is on right now: the live weapon's in Play mode, the preview gun's otherwise.</summary>
        private Transform CurrentGrip(CharacterHandIK ik, bool right)
        {
            if (Application.isPlaying)
                return ik.Target;
            return _preview.HeldGrip(right ? WeaponGrip.RightHand : WeaponGrip.LeftHand);
        }

        private void DrawPreview()
        {
            if (Application.isPlaying)
            {
                EditorGUILayout.LabelField("Play mode: the live pawn's own weapons are shown - the preview is for edit mode.", EditorStyles.wordWrappedMiniLabel);
                return;
            }

            var carrier = _pawn.GetComponentInChildren<WeaponCarrier>(true);
            if (carrier == null || !_preview.Bind(carrier))
            {
                EditorGUILayout.HelpBox("Nothing to preview: this pawn needs a WeaponCarrier with weapon mounts and starting weapons.", MessageType.None);
                return;
            }

            EditorGUILayout.Space(2f);
            bool on = EditorTabs.Choice("Weapon preview", previewOn ? 1 : 0, new[] { "Off", "On" }) == 1;
            if (on != previewOn)
                SetPreview(on);

            string[] weaponNames = _preview.Weapons.Select((w, i) => w != null ? $"{i + 1}. {w.DisplayName}" : $"{i + 1}. (none)").ToArray();
            weaponIndex = Mathf.Clamp(weaponIndex, 0, weaponNames.Length - 1);
            weaponIndex = EditorGUILayout.Popup(new GUIContent("Weapon", "The starting weapon shown and tuned below."), weaponIndex, weaponNames);
            weaponHolstered = EditorTabs.Choice("Shown", weaponHolstered ? 1 : 0, new[] { "In hand", "Holstered" }) == 1;
            _preview.InHand = weaponHolstered ? -1 : weaponIndex; // holstered: nothing in hand, every gun on its mount

            using (new EditorGUI.DisabledScope(weaponHolstered || _preview.EyePoint == null))
            {
                string tip = _preview.EyePoint == null
                    ? "This pawn has no Weapon Aim Alignment eye point."
                    : "ADS: the sight on the eye and the barrel down the view, as when aiming in game.";
                using (new EditorGUILayout.HorizontalScope())
                {
                    previewAds = EditorTabs.Choice("Aim", previewAds ? 1 : 0, new[] { "Hip", "ADS" }) == 1;
                    using (new EditorGUI.DisabledScope(!previewAds || !_preview.Running))
                    {
                        if (GUILayout.Button(new GUIContent("View From Eye", tip + " Puts the Scene view camera on the eye to see the aimed view (the game's aim field of view may differ)."), EditorStyles.miniButton, GUILayout.Width(96f)))
                            ViewFromEye();
                    }
                }
            }

            _preview.Aiming = previewAds && !weaponHolstered;

            using (new EditorGUI.DisabledScope(!_preview.Running))
            {
                if (_preview.Clips.Length > 0)
                {
                    string[] clipNames = _preview.Clips.Select(c => c.name).ToArray();
                    int clip = Mathf.Max(0, System.Array.IndexOf(clipNames, _preview.ClipName));
                    _preview.ClipName = clipNames[EditorGUILayout.Popup("Pose", clip, clipNames)];
                    _preview.ClipTime = EditorGUILayout.Slider("Pose time", _preview.ClipTime, 0f, 1f);
                }
            }
        }

        // --- Scene handles ------------------------------------------------------------------------

        private void OnSceneGUI(SceneView view)
        {
            if (_applier == null || _applier.Profile == null || _pawn == null)
            {
                _vfx.Clear();
                return;
            }

            HandleFocusKey(view);

            CharacterBodyProfile profile = _applier.Profile;
            DrawPickDots(profile);

            if (_handle == ColliderHandle)
            {
                if (showCollider) ColliderHandles(profile);
            }
            else if (_handle == RightHandHandle || _handle == LeftHandHandle)
            {
                if (showHands) HandHandle(_handle == RightHandHandle);
            }
            else if (_handle >= 0 && _handle < profile.Sockets.Count)
            {
                if (showSockets) PointHandle(profile, _handle);
            }

            if (showWeapon)
                WeaponModelScene();
            VfxScene();
        }

        /// <summary>A clickable dot on every tunable thing; clicking one makes it the active handle.</summary>
        private void DrawPickDots(CharacterBodyProfile profile)
        {
            Color previous = Handles.color;

            Handles.color = new Color(0.3f, 0.85f, 1f);
            for (int i = 0; showSockets && i < profile.Sockets.Count; i++)
            {
                Transform t = _applier.Find(profile.Sockets[i].name);
                if (t != null && i != _handle)
                    PickDot(SocketPosition(t), Label(t, t.name), i);
            }

            if (showHands && profile.HandGripsSet)
            {
                Handles.color = new Color(1f, 0.6f, 0.2f);
                foreach (bool right in new[] { true, false })
                {
                    int id = right ? RightHandHandle : LeftHandHandle;
                    CharacterHandIK ik = _applier.HandIK(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
                    Transform grip = ik != null ? CurrentGrip(ik, right) : null;
                    if (grip != null && id != _handle)
                    {
                        ik.GoalFor(grip, out Vector3 goal, out _);
                        PickDot(goal, right ? "Right hand" : "Left hand", id);
                    }
                }
            }

            if (showCollider && _handle != ColliderHandle && ColliderFrame(out Vector3 bottom, out Vector3 up, out _))
            {
                Handles.color = new Color(0.4f, 1f, 0.4f);
                DrawCapsule(bottom, up, profile.ColliderHeight, profile.ColliderRadius);
                PickDot(bottom + up * profile.ColliderHeight, "Collider", ColliderHandle);
            }

            Handles.color = previous;
        }

        private void PickDot(Vector3 position, string label, int id)
        {
            float size = HandleUtility.GetHandleSize(position) * 0.06f;
            if (Handles.Button(position, Quaternion.identity, size, size * 1.6f, Handles.SphereHandleCap))
            {
                _handle = id;
                Repaint();
            }

            Handles.Label(position + Vector3.up * size * 1.5f, label, EditorStyles.miniLabel);
        }

        private void PointHandle(CharacterBodyProfile profile, int index)
        {
            CharacterBodyProfile.Socket point = profile.Sockets[index];
            Transform t = _applier.Find(point.name);
            if (t == null || t.parent == null)
                return;

            // Work in the bone's animated pose, not the IK-bent one: the socket is applied to the
            // animated bone (the gun is placed before the IK runs), so mixing the two makes the
            // gun and the hand chase each other while dragging.
            Matrix4x4 bone = UnsolvedMatrix(t.parent);
            Vector3 position = bone.MultiplyPoint3x4(point.position);
            Quaternion rotation = bone.rotation * point.Rotation;

            EditorGUI.BeginChangeCheck();
            if (Tools.current == Tool.Rotate)
                rotation = Handles.RotationHandle(rotation, position);
            else
                position = Handles.PositionHandle(position, Tools.pivotRotation == PivotRotation.Local ? rotation : Quaternion.identity);
            Handles.Label(position + Vector3.up * 0.05f, Label(t, point.name));

            if (!EditorGUI.EndChangeCheck())
                return;

            Undo.RecordObject(profile, "Tune socket");
            point.position = bone.inverse.MultiplyPoint3x4(position);
            point.rotation = (Quaternion.Inverse(bone.rotation) * rotation).eulerAngles;
            EditorUtility.SetDirty(profile);
            Changed(profile);
            Repaint();
        }

        /// <summary>
        /// <paramref name="bone"/>'s world matrix as the animation left it - before the hand IK
        /// bent it, when it's an arm bone the IK moves.
        /// </summary>
        private Matrix4x4 UnsolvedMatrix(Transform bone)
        {
            foreach (HumanBodyBones hand in new[] { HumanBodyBones.RightHand, HumanBodyBones.LeftHand })
            {
                CharacterHandIK ik = _applier.HandIK(hand);
                if (ik != null && ik.TryGetUnsolvedPose(bone, out Vector3 position, out Quaternion rotation))
                    return Matrix4x4.TRS(position, rotation, bone.lossyScale);
            }

            return bone.localToWorldMatrix;
        }

        /// <summary>Where a socket sits on its bone's animated pose (see <see cref="UnsolvedMatrix"/>).</summary>
        private Vector3 SocketPosition(Transform socket) =>
            socket.parent != null ? UnsolvedMatrix(socket.parent).MultiplyPoint3x4(socket.localPosition) : socket.position;

        /// <summary>Wire capsule of the standing collider (plus the crouch height) with sliders for height, radius and crouch height.</summary>
        private void ColliderHandles(CharacterBodyProfile profile)
        {
            if (!ColliderFrame(out Vector3 bottom, out Vector3 up, out Vector3 side))
                return;

            float height = profile.ColliderHeight, radius = profile.ColliderRadius, crouch = profile.CrouchColliderHeight;
            Color previous = Handles.color;

            Handles.color = new Color(0.4f, 1f, 0.4f);
            DrawCapsule(bottom, up, height, radius);
            Handles.color = new Color(0.4f, 1f, 0.4f, 0.5f);
            Handles.DrawWireDisc(bottom + up * crouch, up, radius);

            EditorGUI.BeginChangeCheck();
            Handles.color = new Color(0.4f, 1f, 0.4f);
            Vector3 top = Handles.Slider(bottom + up * height, up, HandleUtility.GetHandleSize(bottom + up * height) * 0.6f, Handles.ArrowHandleCap, 0f);
            Vector3 middle = bottom + up * (height * 0.5f);
            Vector3 edge = Handles.Slider(middle + side * radius, side, HandleUtility.GetHandleSize(middle) * 0.08f, Handles.DotHandleCap, 0f);
            Handles.color = new Color(1f, 0.9f, 0.3f);
            Vector3 crouchTop = Handles.Slider(bottom + up * crouch - side * radius, up, HandleUtility.GetHandleSize(bottom + up * crouch) * 0.08f, Handles.DotHandleCap, 0f);

            Handles.Label(bottom + up * height + side * radius, $"Height {height:0.00}", EditorStyles.miniLabel);
            Handles.Label(middle + side * radius * 1.2f, $"Radius {radius:0.00}", EditorStyles.miniLabel);
            Handles.Label(bottom + up * crouch - side * radius * 1.2f, $"Crouch {crouch:0.00}", EditorStyles.miniLabel);
            Handles.color = previous;

            if (!EditorGUI.EndChangeCheck())
                return;

            Undo.RecordObject(profile, "Tune collider");
            profile.ColliderRadius = Mathf.Max(0.05f, Vector3.Dot(edge - middle, side));
            profile.ColliderHeight = Mathf.Max(profile.ColliderRadius * 2f, Vector3.Dot(top - bottom, up));
            profile.CrouchColliderHeight = Mathf.Clamp(Vector3.Dot(crouchTop - bottom, up), profile.ColliderRadius * 2f, profile.ColliderHeight);
            EditorUtility.SetDirty(profile);
            Changed(profile);
            Repaint();
        }

        /// <summary>The collider's base point (feet), up and side directions.</summary>
        private bool ColliderFrame(out Vector3 bottom, out Vector3 up, out Vector3 side)
        {
            Transform root = _pawn.transform;
            Vector3 centerXZ = _pawn.TryGetComponent(out CharacterController controller) ? new Vector3(controller.center.x, 0f, controller.center.z) : Vector3.zero;
            bottom = root.TransformPoint(centerXZ);
            up = root.up;
            side = root.right;
            return controller != null;
        }

        private static void DrawCapsule(Vector3 bottom, Vector3 up, float height, float radius)
        {
            radius = Mathf.Min(radius, height * 0.5f);
            Vector3 low = bottom + up * radius, high = bottom + up * (height - radius);
            Vector3 a = Vector3.Cross(up, Vector3.forward).sqrMagnitude > 1e-4f ? Vector3.Cross(up, Vector3.forward).normalized : Vector3.right;
            Vector3 b = Vector3.Cross(up, a);

            Handles.DrawWireDisc(low, up, radius);
            Handles.DrawWireDisc(high, up, radius);
            foreach (Vector3 d in new[] { a, -a, b, -b })
                Handles.DrawLine(low + d * radius, high + d * radius);
            Handles.DrawWireArc(high, a, b, 180f, radius);
            Handles.DrawWireArc(high, b, -a, 180f, radius);
            Handles.DrawWireArc(low, a, -b, 180f, radius);
            Handles.DrawWireArc(low, b, a, 180f, radius);
        }

        private void HandHandle(bool right)
        {
            CharacterBodyProfile profile = _applier.Profile;
            CharacterHandIK ik = _applier.HandIK(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Transform grip = ik != null ? CurrentGrip(ik, right) : null;
            if (grip == null || !profile.HandGripsSet)
                return;

            ik.GoalFor(grip, out Vector3 position, out Quaternion rotation);

            EditorGUI.BeginChangeCheck();
            if (Tools.current == Tool.Rotate)
                rotation = Handles.RotationHandle(rotation, position);
            else
                position = Handles.PositionHandle(position, Tools.pivotRotation == PivotRotation.Local ? rotation : grip.rotation);
            Handles.Label(position + Vector3.up * 0.05f, right ? "Right hand" : "Left hand");

            if (!EditorGUI.EndChangeCheck())
                return;

            Undo.RecordObject(profile, "Tune hand on grip");
            Quaternion inverse = Quaternion.Inverse(grip.rotation);
            var offset = new CharacterBodyProfile.HandGrip
            {
                position = inverse * (position - grip.position),
                rotation = (inverse * rotation).eulerAngles,
            };
            if (right) profile.RightHandGrip = offset; else profile.LeftHandGrip = offset;
            EditorUtility.SetDirty(profile);
            Changed(profile);
            Repaint();
        }

        // --- Actions ------------------------------------------------------------------------------

        /// <summary>After a profile edit: live pawns update through the profile's event; in edit mode apply to the open prefab.</summary>
        private void Changed(CharacterBodyProfile profile)
        {
            profile.NotifyChanged();
            if (Application.isPlaying || _applier == null)
                return;

            var touched = new List<Object>();
            foreach (CharacterBodyProfileApplier.Binding binding in _applier.Bindings)
            {
                if (binding.transform != null)
                    touched.Add(binding.transform);
            }

            if (_pawn.TryGetComponent(out CharacterController controller)) touched.Add(controller);
            if (_pawn.TryGetComponent(out CharacterMotor motor)) touched.Add(motor);
            CharacterHandIK rightIK = _applier.HandIK(HumanBodyBones.RightHand), leftIK = _applier.HandIK(HumanBodyBones.LeftHand);
            if (rightIK != null) touched.Add(rightIK);
            if (leftIK != null) touched.Add(leftIK);
            Undo.RecordObjects(touched.ToArray(), "Apply body profile");
            _applier.Apply();
            EditorSceneManager.MarkSceneDirty(_pawn.scene);
        }

        private static void Revert(CharacterBodyProfile profile)
        {
            if (!s_snapshots.TryGetValue(profile.GetInstanceID(), out string json))
                return;
            Undo.RecordObject(profile, "Revert body profile");
            EditorJsonUtility.FromJsonOverwrite(json, profile);
            EditorUtility.SetDirty(profile);
            profile.NotifyChanged();
        }

        private void SaveAsNew(CharacterBodyProfile profile)
        {
            string path = EditorUtility.SaveFilePanelInProject("Save Body Profile", profile.name + "_Copy", "asset", "Where to save the new body profile.", Path.GetDirectoryName(AssetDatabase.GetAssetPath(profile)));
            if (string.IsNullOrEmpty(path))
                return;

            CharacterBodyProfile copy = Instantiate(profile);
            AssetDatabase.CreateAsset(copy, path);
            AssetDatabase.SaveAssets();

            // In Play mode the live edits move to the copy; the original goes back to how it was.
            if (Application.isPlaying)
            {
                Revert(profile);
                Debug.Log($"Character Creator: saved {path}. This pawn uses it until Play mode stops - assign it on the pawn prefab to keep it.", copy);
            }

            AssignProfile(copy);
        }

        private void AssignProfile(CharacterBodyProfile profile)
        {
            if (Application.isPlaying)
            {
                _applier.Profile = profile;
                return;
            }

            var so = new SerializedObject(_applier);
            so.FindProperty("profile").objectReferenceValue = profile;
            so.ApplyModifiedProperties();
            Changed(profile);
        }

        private void CreateProfile(GameObject pawn)
        {
            Animator animator = CharacterModelSwap.FindHumanoidAnimator(pawn);
            if (animator == null)
            {
                EditorUtility.DisplayDialog("Character Creator", "This pawn has no Animator with a Humanoid avatar.", "OK");
                return;
            }

            EnsureFolder(ProfilesFolder);
            string path = EditorUtility.SaveFilePanelInProject("Create Body Profile", pawn.name + "_Body", "asset", "Where to save the body profile.", ProfilesFolder);
            if (string.IsNullOrEmpty(path))
                return;

            var profile = CreateInstance<CharacterBodyProfile>();
            var bindings = new List<CharacterBodyProfileApplier.Binding>();
            foreach ((Transform helper, HumanBodyBones bone) in FindSockets(animator))
            {
                profile.Sockets.Add(new CharacterBodyProfile.Socket
                {
                    name = helper.name,
                    bone = bone,
                    position = helper.localPosition,
                    rotation = helper.localEulerAngles,
                });
                bindings.Add(new CharacterBodyProfileApplier.Binding { name = helper.name, transform = helper });
            }

            pawn.TryGetComponent(out CharacterMotor motor);
            if (pawn.TryGetComponent(out CharacterController controller))
            {
                profile.ColliderHeight = controller.height;
                profile.ColliderRadius = controller.radius;
            }

            if (motor != null)
                profile.CrouchColliderHeight = new SerializedObject(motor).FindProperty("crouchColliderHeight").floatValue;

            foreach (CharacterHandIK ik in pawn.GetComponentsInChildren<CharacterHandIK>(true))
            {
                var grip = new CharacterBodyProfile.HandGrip { position = ik.PositionOffset, rotation = ik.RotationOffset };
                if (ik.Hand == HumanBodyBones.RightHand) profile.RightHandGrip = grip;
                else if (ik.Hand == HumanBodyBones.LeftHand) profile.LeftHandGrip = grip;
            }

            profile.HandGripsSet = true;

            AssetDatabase.CreateAsset(profile, path);
            AssetDatabase.SaveAssets();

            if (!pawn.TryGetComponent(out CharacterBodyProfileApplier applier))
                applier = Undo.AddComponent<CharacterBodyProfileApplier>(pawn);
            Undo.RecordObject(applier, "Create body profile");
            applier.Configure(profile, animator, motor, bindings);
            EditorUtility.SetDirty(applier);
            EditorSceneManager.MarkSceneDirty(pawn.scene);

            Debug.Log($"Character Creator: created {path} with {bindings.Count} sockets ({string.Join(", ", bindings.Select(b => b.name))}). Save the prefab to keep the binding.", profile);
        }

        /// <summary>Transforms added under Humanoid bones (not part of the model file) - the things a body profile places.</summary>
        private static IEnumerable<(Transform, HumanBodyBones)> FindSockets(Animator animator)
        {
            HumanDescription description = animator.avatar.humanDescription;
            var byName = new Dictionary<string, Transform>();
            foreach (Transform t in animator.GetComponentsInChildren<Transform>(true))
                byName.TryAdd(t.name, t);

            var fromModel = new HashSet<Transform>();
            foreach (SkeletonBone bone in description.skeleton)
            {
                if (byName.TryGetValue(bone.name, out Transform t))
                    fromModel.Add(t);
            }

            string[] humanNames = HumanTrait.BoneName;
            foreach (HumanBone human in description.human)
            {
                int index = System.Array.IndexOf(humanNames, human.humanName);
                if (index < 0 || index >= (int)HumanBodyBones.LastBone || !byName.TryGetValue(human.boneName, out Transform bone))
                    continue;

                foreach (Transform child in bone)
                {
                    if (!fromModel.Contains(child))
                        yield return (child, (HumanBodyBones)index);
                }
            }
        }

        /// <summary>A friendly name for a socket, from what the pawn uses it for.</summary>
        private string Label(Transform point, string fallback)
        {
            if (point == null || _pawn == null)
                return fallback;

            var mounts = _pawn.GetComponentInChildren<CharacterWeaponMounts>(true);
            if (mounts != null)
            {
                if (mounts.RightHandPoint != null && mounts.RightHandPoint.IsChildOf(point))
                    return $"Gun in hand  ({point.name})";

                SerializedProperty array = new SerializedObject(mounts).FindProperty("mounts");
                for (int i = 0; i < array.arraySize; i++)
                {
                    SerializedProperty element = array.GetArrayElementAtIndex(i);
                    if (element.FindPropertyRelative("point").objectReferenceValue == point &&
                        element.FindPropertyRelative("mount").objectReferenceValue is WeaponMount mount)
                        return $"{mount.DisplayName} mount  ({point.name})";
                }
            }

            var anchors = _pawn.GetComponentInChildren<CharacterCameraAnchor>(true);
            if (anchors != null && anchors.Anchors.Any(a => a.source == point))
                return $"{(point.name.Contains("Aim") ? "Aim camera" : "Camera")}  ({point.name})";

            return point.name;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
