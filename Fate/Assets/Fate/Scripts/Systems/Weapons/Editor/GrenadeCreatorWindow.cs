using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.InputActions;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Makes and tunes grenades.
    ///
    /// Create: wraps a mesh in a projectile prefab (Rigidbody, fitted collider, bouncy physics
    /// material, audio source, <see cref="GrenadeProjectile"/>), plus a <see cref="GrenadeArchetype"/>
    /// started from a preset or another grenade, using a shared <see cref="GrenadeAudioProfile"/> and
    /// <see cref="GrenadeVfxProfile"/> from the library. Everything goes in Weapons/Grenades/&lt;Name&gt;/, and the grenade is listed
    /// in the <see cref="GrenadeCatalog"/>.
    ///
    /// Edit: stats, the projectile's physics, and separate Audio and VFX sections - the same model
    /// as guns: a shared profile each, plus this grenade's own per-slot changes. In Play mode, throw it from the Scene view camera.
    ///
    /// Pawn: adds grenade throwing to a character pawn prefab and wires it up.
    /// </summary>
    public class GrenadeCreatorWindow : EditorWindow
    {
        private const string GrenadesFolder = "Assets/Fate/Assets/Weapons/Grenades";
        private const string InputActionsFolder = "Assets/Fate/Assets/Resources/Input/Actions";

        private enum Preset { Frag, Impact, Sticky, Smoke, Flash }

        private enum Tab { Create, Edit, Pawn }

        [SerializeField] private Tab tab;

        // Create
        [SerializeField] private string newName = "Frag_Grenade";
        [SerializeField] private GameObject mesh;
        [SerializeField] private float meshScale = 1f;
        [SerializeField] private Preset preset = Preset.Frag;
        [SerializeField] private GrenadeArchetype copyFrom;
        [SerializeField] private GrenadeAudioProfile audioProfile;
        [SerializeField] private GrenadeVfxProfile vfxProfile;
        private bool _profilesChosen;
        [SerializeField] private WeaponFinish finish;
        [SerializeField] private float mass = 0.4f;
        [SerializeField] private float bounciness = 0.3f;

        // Edit
        [SerializeField] private GrenadeArchetype editing;
        private enum EditSection { Stats, Physics, Audio, Vfx, Finish }

        private static readonly string[] EditSectionNames = { "Stats", "Projectile Physics", "Audio", "VFX", "Finish" };

        [SerializeField] private EditSection editSection;
        [SerializeField] private bool showRadius = true;
        [SerializeField] private bool vfxPreviewOn;
        [SerializeField] private int vfxShown = VfxPreview.Bits(WeaponVfxSlot.GrenadeTrail);
        [SerializeField] private bool trailHandle;

        private readonly VfxPreview _vfx = new();
        [SerializeField] private float testSpeedScale = 1f;

        // Pawn
        [SerializeField] private GameObject pawn;
        [SerializeField] private int startingCount = 2;

        private GrenadeArchetype[] _archetypes;
        private Vector2 _scroll;

        [MenuItem("Fate/Tools/Grenade Creator", priority = 203)]
        private static void Open() => GetWindow<GrenadeCreatorWindow>("Grenade Creator");

        private void OnEnable()
        {
            EditorApplication.projectChanged += Forget;
            SceneView.duringSceneGui += OnSceneGUI;
            PrefabStage.prefabStageOpened += HandleStageChanged;
            PrefabStage.prefabStageClosing += HandleStageChanged;
        }

        private void HandleStageChanged(PrefabStage stage) => Repaint();

        /// <summary>The open prefab stage, when it's <paramref name="archetype"/>'s projectile.</summary>
        private static PrefabStage OpenStageOf(GrenadeArchetype archetype)
        {
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && archetype != null && archetype.Projectile != null &&
                   stage.assetPath == AssetDatabase.GetAssetPath(archetype.Projectile) ? stage : null;
        }

        private void OnDisable()
        {
            EditorApplication.projectChanged -= Forget;
            SceneView.duringSceneGui -= OnSceneGUI;
            PrefabStage.prefabStageOpened -= HandleStageChanged;
            PrefabStage.prefabStageClosing -= HandleStageChanged;
            _vfx.Clear();
        }

        /// <summary>The open prefab's projectile, when it's <paramref name="archetype"/>'s (the radius and VFX previews only show on it).</summary>
        private static GrenadeProjectile OpenProjectile(GrenadeArchetype archetype)
        {
            PrefabStage stage = OpenStageOf(archetype);
            return stage != null ? stage.prefabContentsRoot.GetComponent<GrenadeProjectile>() : null;
        }

        private void Forget() => _archetypes = null;

        // An empty result isn't kept: the asset search can briefly find nothing right after a recompile.
        private GrenadeArchetype[] Archetypes =>
            _archetypes is { Length: > 0 } ? _archetypes : _archetypes = AssetDatabase.FindAssets("t:GrenadeArchetype")
                .Select(guid => AssetDatabase.LoadAssetAtPath<GrenadeArchetype>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(a => a != null)
                .OrderBy(a => a.name)
                .ToArray();

        private void OnGUI()
        {
            tab = (Tab)EditorTabs.Main((int)tab, new[] { "Create", "Edit", "Add To Pawn" });

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            switch (tab)
            {
                case Tab.Create: DrawCreate(); break;
                case Tab.Edit: DrawEdit(); break;
                case Tab.Pawn: DrawPawn(); break;
            }

            EditorGUILayout.EndScrollView();
        }

        // --- Create -------------------------------------------------------------------------------

        private void DrawCreate()
        {
            newName = EditorGUILayout.TextField(new GUIContent("Name", "Asset and folder name, e.g. M67_Frag."), newName);
            mesh = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Mesh", "The grenade's model file or prefab. Optional - empty makes a sphere placeholder."), mesh, typeof(GameObject), false);
            meshScale = EditorGUILayout.FloatField(new GUIContent("Mesh scale", "Grenades are ~7-12 cm. Scale the mesh if it was authored at a different size."), meshScale);

            EditorGUI.BeginChangeCheck();
            copyFrom = (GrenadeArchetype)EditorGUILayout.ObjectField(new GUIContent("Copy from", "Start stats, audio and VFX (its profiles and its own changes) as a copy of this grenade. Empty = use the preset."), copyFrom, typeof(GrenadeArchetype), false);
            if (copyFrom == null)
            {
                preset = (Preset)EditorGUILayout.EnumPopup(new GUIContent("Preset", "Starting stats. Everything can be tuned afterwards."), preset);
                EditorGUILayout.LabelField(PresetDescription(preset), EditorStyles.wordWrappedMiniLabel);
            }

            if (EditorGUI.EndChangeCheck() || (!_profilesChosen && audioProfile == null && vfxProfile == null))
            {
                audioProfile = copyFrom != null ? copyFrom.AudioProfile : PresetProfile<GrenadeAudioProfile>(preset);
                vfxProfile = copyFrom != null ? copyFrom.VfxProfile : PresetProfile<GrenadeVfxProfile>(preset);
                _profilesChosen = false;
            }

            EditorGUI.BeginChangeCheck();
            audioProfile = WeaponLibraries.Popup(new GUIContent("Audio profile", "Its sounds (ready, throw, fuse, bounce, stick, detonation). Starts as the copied grenade's, or a profile whose name has the preset in it (e.g. 'GrenadeAudio_Smoke'). Fine-tune per slot in the Edit tab."),
                audioProfile, WeaponLibraries.Profiles<GrenadeAudioProfile>(), "(none - silent)");
            vfxProfile = WeaponLibraries.Popup(new GUIContent("VFX profile", "Its effects (trail, blast, scorch, lingering) and blast camera shake. Starts as the copied grenade's, or a profile whose name has the preset in it (e.g. 'GrenadeVfx_Smoke'). Fine-tune per slot in the Edit tab."),
                vfxProfile, WeaponLibraries.Profiles<GrenadeVfxProfile>(), "(none)");
            if (EditorGUI.EndChangeCheck())
                _profilesChosen = true;

            finish = WeaponLibraries.Popup(new GUIContent("Finish", "Materials for the grenade, from the finish library (same finishes as guns)."), finish, WeaponLibraries.Entries<WeaponFinish>().ToList(),
                copyFrom != null ? "(copy's)" : "(mesh's own)");

            EditorGUILayout.LabelField("Physics", EditorStyles.boldLabel);
            mass = EditorGUILayout.FloatField(new GUIContent("Mass (kg)"), mass);
            bounciness = EditorGUILayout.Slider(new GUIContent("Bounciness"), bounciness, 0f, 1f);

            string folder = $"{GrenadesFolder}/{newName}";
            EditorGUILayout.LabelField($"Goes in {folder}/", EditorStyles.miniLabel);

            string problem = CreateProblem(folder);
            if (problem != null)
                EditorGUILayout.HelpBox(problem, MessageType.None);

            using (new EditorGUI.DisabledScope(problem != null))
            {
                if (GUILayout.Button("Create Grenade", GUILayout.Height(24f)))
                    Create(folder);
            }
        }

        private string CreateProblem(string folder)
        {
            if (string.IsNullOrWhiteSpace(newName) || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Give it a name that works as a file name.";
            if (AssetDatabase.LoadAssetAtPath<Object>($"{folder}/{newName}.asset") != null || AssetDatabase.LoadAssetAtPath<Object>($"{folder}/{newName}.prefab") != null)
                return "A grenade with this name already exists.";
            if (meshScale <= 0f)
                return "Mesh scale must be above zero.";
            return null;
        }

        /// <summary>The library profile for a preset: the first whose name has the preset's name in it.</summary>
        private static T PresetProfile<T>(Preset value) where T : ScriptableObject
        {
            string key = value.ToString();
            return WeaponLibraries.Profiles<T>().FirstOrDefault(p => p.name.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string PresetDescription(Preset value) => value switch
        {
            Preset.Frag => "Bounces, 3.5 s cookable fuse, big damaging blast.",
            Preset.Impact => "Goes off on the first hit. Smaller blast, no cooking.",
            Preset.Sticky => "Sticks to the first thing it hits, 2.5 s fuse.",
            Preset.Smoke => "Bounces, 2 s fuse, no damage - leaves a smoke cloud (set Lingering in its look).",
            Preset.Flash => "Bounces, 1.8 s fuse, no damage - reports characters who saw it as flashed.",
            _ => "",
        };

        private static void ApplyPreset(SerializedObject archetype, Preset value)
        {
            SerializedProperty stats = archetype.FindProperty("stats");
            void Set(string field, float v) => stats.FindPropertyRelative(field).floatValue = v;
            void SetBool(string field, bool v) => stats.FindPropertyRelative(field).boolValue = v;
            void SetEnum(string field, int v) => stats.FindPropertyRelative(field).enumValueIndex = v;

            switch (value)
            {
                case Preset.Frag:
                    SetEnum("trigger", (int)GrenadeTrigger.Fuse); SetEnum("payload", (int)GrenadePayload.Explosive);
                    Set("fuseTime", 3.5f); SetBool("canCook", true); Set("radius", 6f); Set("damage", 120f); Set("force", 900f);
                    break;
                case Preset.Impact:
                    SetEnum("trigger", (int)GrenadeTrigger.Impact); SetEnum("payload", (int)GrenadePayload.Explosive);
                    SetBool("canCook", false); Set("radius", 4f); Set("damage", 90f); Set("force", 700f); Set("throwSpeed", 20f);
                    break;
                case Preset.Sticky:
                    SetEnum("trigger", (int)GrenadeTrigger.Sticky); SetEnum("payload", (int)GrenadePayload.Explosive);
                    Set("fuseTime", 2.5f); SetBool("canCook", false); Set("radius", 4.5f); Set("damage", 110f); Set("force", 800f);
                    break;
                case Preset.Smoke:
                    SetEnum("trigger", (int)GrenadeTrigger.Fuse); SetEnum("payload", (int)GrenadePayload.Smoke);
                    Set("fuseTime", 2f); SetBool("canCook", false); Set("radius", 5f); Set("damage", 0f); Set("force", 0f);
                    break;
                case Preset.Flash:
                    SetEnum("trigger", (int)GrenadeTrigger.Fuse); SetEnum("payload", (int)GrenadePayload.Flash);
                    Set("fuseTime", 1.8f); SetBool("canCook", false); Set("radius", 12f); Set("damage", 0f); Set("force", 0f); Set("flashDuration", 4f);
                    break;
            }
        }

        private void Create(string folder)
        {
            EnsureFolder(folder);

            // Physics material
            var physics = new PhysicsMaterial($"{newName}_Bounce")
            {
                bounciness = bounciness,
                dynamicFriction = 0.6f,
                staticFriction = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
            };
            AssetDatabase.CreateAsset(physics, $"{folder}/{newName}_Bounce.asset");

            // Prefab
            string prefabPath = $"{folder}/{newName}.prefab";
            var root = new GameObject(newName);
            GameObject prefab;
            try
            {
                GameObject visual;
                if (mesh != null)
                {
                    visual = PrefabUtility.InstantiatePrefab(mesh, root.transform) as GameObject;
                    if (visual == null)
                        visual = Instantiate(mesh, root.transform);
                    visual.name = "Model";
                }
                else
                {
                    visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    visual.name = "Model (placeholder)";
                    DestroyImmediate(visual.GetComponent<Collider>());
                    visual.transform.SetParent(root.transform, false);
                    visual.transform.localScale = Vector3.one * 0.09f;
                }

                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                if (mesh != null)
                    visual.transform.localScale = Vector3.one * meshScale;
                foreach (Collider stray in visual.GetComponentsInChildren<Collider>())
                    DestroyImmediate(stray);

                FitCollider(root, visual, physics);

                var body = root.AddComponent<Rigidbody>();
                body.mass = Mathf.Max(0.01f, mass);
                body.linearDamping = 0.05f;
                body.angularDamping = 0.6f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

                var audio = root.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 1f;
                audio.rolloffMode = AudioRolloffMode.Linear;
                audio.maxDistance = 30f;

                var trailPoint = new GameObject("TrailPoint");
                trailPoint.transform.SetParent(root.transform, false);

                var projectile = root.AddComponent<GrenadeProjectile>();
                var so = new SerializedObject(projectile);
                so.FindProperty("audioSource").objectReferenceValue = audio;
                so.FindProperty("trailPoint").objectReferenceValue = trailPoint.transform;
                FillFinishSlots(so, root);
                so.ApplyModifiedPropertiesWithoutUndo();

                prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                DestroyImmediate(root);
            }

            if (prefab == null)
            {
                Debug.LogError($"Grenade Creator: couldn't save {prefabPath}.");
                return;
            }

            // Archetype. A copy keeps the source's own effect changes; the set is the one picked.
            GrenadeArchetype archetype = copyFrom != null ? Instantiate(copyFrom) : CreateInstance<GrenadeArchetype>();
            var archetypeSO = new SerializedObject(archetype);
            archetypeSO.FindProperty("id").stringValue = "";
            archetypeSO.FindProperty("displayName").stringValue = newName.Replace('_', ' ');
            archetypeSO.FindProperty("projectile").objectReferenceValue = prefab.GetComponent<GrenadeProjectile>();
            archetypeSO.FindProperty("audioProfile").objectReferenceValue = audioProfile;
            archetypeSO.FindProperty("vfxProfile").objectReferenceValue = vfxProfile;
            if (finish != null)
                archetypeSO.FindProperty("finish").objectReferenceValue = finish;
            if (copyFrom == null)
                ApplyPreset(archetypeSO, preset);
            archetypeSO.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(archetype, $"{folder}/{newName}.asset");
            WeaponCatalogs.SetListed(archetype, true);

            AssetDatabase.SaveAssets();
            _archetypes = null;
            editing = archetype;
            tab = Tab.Edit;
            Selection.activeObject = archetype;
            Debug.Log($"Grenade Creator: made {folder}/{newName}. Fine-tune its sounds and effects per slot in the Edit tab, then add it to a pawn (Add To Pawn tab).", archetype);
        }

        /// <summary>
        /// Every material slot of the projectile's mesh renderers becomes a finish slot taking the
        /// finish material of the same index - like the Weapon Creator's Fill Slots From Renderers.
        /// </summary>
        private static void FillFinishSlots(SerializedObject projectile, GameObject root)
        {
            SerializedProperty list = projectile.FindProperty("finishSlots");
            list.ClearArray();
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is not (MeshRenderer or SkinnedMeshRenderer))
                    continue;
                for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                {
                    list.arraySize++;
                    SerializedProperty slot = list.GetArrayElementAtIndex(list.arraySize - 1);
                    slot.FindPropertyRelative("renderer").objectReferenceValue = renderer;
                    slot.FindPropertyRelative("materialSlot").intValue = i;
                    slot.FindPropertyRelative("finishMaterial").intValue = i;
                }
            }
        }

        /// <summary>A sphere for roundish meshes, a capsule for long ones, sized to the renderers.</summary>
        private static void FitCollider(GameObject root, GameObject visual, PhysicsMaterial physics)
        {
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(root.transform.position, Vector3.one * 0.09f);
            foreach (Renderer r in renderers)
                bounds.Encapsulate(r.bounds);

            Vector3 centre = root.transform.InverseTransformPoint(bounds.center);
            Vector3 size = bounds.size;
            float longest = Mathf.Max(size.x, size.y, size.z);
            float shortest = Mathf.Max(0.01f, Mathf.Min(size.x, size.y, size.z));

            Collider collider;
            if (longest / shortest > 1.6f)
            {
                var capsule = root.AddComponent<CapsuleCollider>();
                capsule.center = centre;
                capsule.direction = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
                float across = capsule.direction switch { 0 => Mathf.Max(size.y, size.z), 1 => Mathf.Max(size.x, size.z), _ => Mathf.Max(size.x, size.y) };
                capsule.radius = across * 0.5f;
                capsule.height = longest;
                collider = capsule;
            }
            else
            {
                var sphere = root.AddComponent<SphereCollider>();
                sphere.center = centre;
                sphere.radius = longest * 0.5f;
                collider = sphere;
            }

            collider.sharedMaterial = physics;
        }

        // --- Edit ---------------------------------------------------------------------------------

        private void DrawEdit()
        {
            GrenadeArchetype[] all = Archetypes;
            if (all.Length == 0)
            {
                EditorGUILayout.HelpBox("No grenades yet - make one in the Create tab.", MessageType.Info);
                return;
            }

            // Like the Character Creator: follow the open grenade prefab, and picking a grenade opens it.
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (!Application.isPlaying && stage != null)
            {
                GrenadeArchetype open = all.FirstOrDefault(a => a.Projectile != null && AssetDatabase.GetAssetPath(a.Projectile) == stage.assetPath);
                if (open != null)
                    editing = open;
            }

            int current = System.Array.IndexOf(all, editing);
            int picked = EditorGUILayout.Popup(new GUIContent("Grenade", "Picking one opens its projectile prefab."), current, all.Select(a => a.name).ToArray());
            if (picked != current && picked >= 0)
            {
                editing = all[picked];
                if (!Application.isPlaying && editing.Projectile != null)
                    AssetDatabase.OpenAsset(editing.Projectile.gameObject);
            }
            if (editing == null)
                return;

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Select Asset", EditorStyles.miniButtonLeft))
                    Selection.activeObject = editing;
                using (new EditorGUI.DisabledScope(editing.Projectile == null))
                {
                    if (GUILayout.Button("Open Prefab", EditorStyles.miniButtonRight))
                        AssetDatabase.OpenAsset(editing.Projectile.gameObject);
                }
            }

            // Outside Play mode you edit with the prefab open (saved with it - Ctrl+S, or Auto Save).
            if (!Application.isPlaying && editing.Projectile != null && OpenStageOf(editing) == null)
            {
                EditorGUILayout.HelpBox("This grenade's prefab isn't open - open it to edit.", MessageType.Info);
                if (GUILayout.Button("Open Prefab"))
                    AssetDatabase.OpenAsset(editing.Projectile.gameObject);
                return;
            }

            WeaponCatalogs.Toggle(editing);

            var so = new SerializedObject(editing);
            DrawIdentity(so);
            so.ApplyModifiedProperties();

            // Shown on every sub tab, so its toggle sits above them.
            bool radius = EditorGUILayout.ToggleLeft(new GUIContent("Show blast radius in the Scene view",
                "A sphere the size of the blast, with damage rings from the falloff curve, drawn on this grenade's open prefab - on every sub tab."), showRadius);
            if (radius != showRadius)
            {
                showRadius = radius;
                SceneView.RepaintAll();
            }

            EditorGUILayout.Space(4f);
            editSection = (EditSection)EditorTabs.Sub((int)editSection, EditSectionNames);
            switch (editSection)
            {
                case EditSection.Stats:
                    so.Update();
                    DrawStats(so);
                    if (so.ApplyModifiedProperties())
                        SceneView.RepaintAll(); // the radius preview follows the numbers
                    break;
                case EditSection.Physics:
                    DrawPhysics(editing);
                    break;
                case EditSection.Audio:
                    DrawAudio(editing);
                    break;
                case EditSection.Vfx:
                    DrawVfx(editing);
                    break;
                case EditSection.Finish:
                    so.Update();
                    EditorGUILayout.PropertyField(so.FindProperty("finish"), new GUIContent("Finish", "Materials from the finish library, put on the projectile's finish slots when thrown. Empty = the mesh's own materials."));
                    so.ApplyModifiedProperties();
                    break;
            }

            EditorGUILayout.Space();
            DrawTest(editing);
        }

        private static void DrawIdentity(SerializedObject so)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.PropertyField(so.FindProperty("id"));
                EditorGUILayout.PropertyField(so.FindProperty("displayName"));
                EditorGUILayout.PropertyField(so.FindProperty("icon"));
                EditorGUILayout.PropertyField(so.FindProperty("projectile"));
            }
        }

        private void DrawStats(SerializedObject so)
        {
            EditorGUILayout.LabelField("How many a character carries and the cooldown between throws are set per character (Character Creator → Inventory).", EditorStyles.wordWrappedMiniLabel);
            {
                SerializedProperty stats = so.FindProperty("stats");
                var trigger = (GrenadeTrigger)stats.FindPropertyRelative("trigger").enumValueIndex;
                var payload = (GrenadePayload)stats.FindPropertyRelative("payload").enumValueIndex;

                SerializedProperty it = stats.Copy();
                SerializedProperty end = stats.GetEndProperty();
                bool enter = true;
                while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
                {
                    enter = false;
                    if (!Relevant(it.name, trigger, payload))
                        continue;
                    EditorGUILayout.PropertyField(it, true);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    int presetIndex = EditorGUILayout.Popup(new GUIContent("Reset to preset", "Overwrites trigger, payload and blast numbers."), -1,
                        System.Enum.GetNames(typeof(Preset)).Select(n => new GUIContent(n)).ToArray(), GUILayout.Width(260f));
                    if (presetIndex >= 0)
                        ApplyPreset(so, (Preset)presetIndex);
                }
            }
        }

        /// <summary>Hides stats that don't apply to this trigger / payload.</summary>
        private static bool Relevant(string field, GrenadeTrigger trigger, GrenadePayload payload) => field switch
        {
            "fuseTime" => trigger != GrenadeTrigger.Impact,
            "canCook" => trigger != GrenadeTrigger.Impact,
            "armTime" => trigger == GrenadeTrigger.Impact,
            "damage" or "falloff" => payload != GrenadePayload.Smoke,
            "force" or "upwardsModifier" => payload == GrenadePayload.Explosive,
            "blockedByWalls" => payload != GrenadePayload.Smoke,
            "flashDuration" => payload == GrenadePayload.Flash,
            _ => true,
        };

        private void DrawPhysics(GrenadeArchetype archetype)
        {
            if (archetype.Projectile == null)
                EditorGUILayout.HelpBox("This grenade has no projectile prefab.", MessageType.None);
            else
            {
                // The open prefab's contents (saved with the prefab), else the asset (Play mode, saved now).
                PrefabStage stage = OpenStageOf(archetype);
                GameObject prefab = stage != null ? stage.prefabContentsRoot : archetype.Projectile.gameObject;
                var body = prefab.GetComponent<Rigidbody>();
                var collider = prefab.GetComponentInChildren<Collider>();

                if (body != null)
                {
                    EditorGUI.BeginChangeCheck();
                    float newMass = EditorGUILayout.FloatField("Mass (kg)", body.mass);
                    float drag = EditorGUILayout.FloatField(new GUIContent("Air drag", "Slows it in flight. The arc preview accounts for it."), body.linearDamping);
                    float spinDrag = EditorGUILayout.FloatField(new GUIContent("Spin drag", "How quickly it stops rolling."), body.angularDamping);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(body, "Grenade physics");
                        body.mass = Mathf.Max(0.01f, newMass);
                        body.linearDamping = Mathf.Max(0f, drag);
                        body.angularDamping = Mathf.Max(0f, spinDrag);
                        SaveProjectile(prefab);
                    }
                }
                else
                {
                    EditorGUILayout.HelpBox("The projectile has no Rigidbody.", MessageType.Warning);
                }

                if (collider != null)
                {
                    PhysicsMaterial material = collider.sharedMaterial;
                    EditorGUI.BeginChangeCheck();
                    material = (PhysicsMaterial)EditorGUILayout.ObjectField("Physics material", material, typeof(PhysicsMaterial), false);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(collider, "Grenade physics material");
                        collider.sharedMaterial = material;
                        SaveProjectile(prefab);
                    }

                    if (material != null)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            EditorGUI.BeginChangeCheck();
                            float bounce = EditorGUILayout.Slider("Bounciness", material.bounciness, 0f, 1f);
                            float friction = EditorGUILayout.Slider("Friction", material.dynamicFriction, 0f, 1f);
                            if (EditorGUI.EndChangeCheck())
                            {
                                Undo.RecordObject(material, "Grenade bounce");
                                material.bounciness = bounce;
                                material.dynamicFriction = friction;
                                material.staticFriction = friction;
                                EditorUtility.SetDirty(material);
                            }
                        }
                    }
                }
                else
                {
                    EditorGUILayout.HelpBox("The projectile has no Collider.", MessageType.Warning);
                }
            }
        }

        /// <summary>
        /// Same model as guns, in two sections: Audio (a grenade audio profile) and VFX (a grenade
        /// VFX profile), each with per-slot changes for this grenade only. The profiles' tuning
        /// numbers (sound ranges; camera shake) belong to the profile and are shared.
        /// </summary>
        private static void DrawAudio(GrenadeArchetype archetype)
        {
            {
                ProfileSectionGUI.Draw<GrenadeAudioProfile, WeaponSoundSlot, WeaponSoundCue>("Audio", archetype, "audioProfile", "GrenadeAudio_",
                    GrenadeAudioProfile.Slots, cue => cue.Slot,
                    (profile, slot) => profile.Get(slot), (profile, slot, cue) => profile.Set(slot, cue),
                    slot => archetype.EffectOverrides.Get(slot), (slot, cue) => archetype.EffectOverrides.Set(slot, cue),
                    archetype.EffectOverrides.ClearSounds, new[] { "bounceSoundMinSpeed", "detonationSoundRange" }, "sound");
            }

        }

        private void DrawVfx(GrenadeArchetype archetype)
        {
            ProfileSectionGUI.Draw<GrenadeVfxProfile, WeaponVfxSlot, WeaponVfx>("VFX", archetype, "vfxProfile", "GrenadeVfx_",
                GrenadeVfxProfile.Slots, vfx => vfx.Slot,
                (profile, slot) => profile.Get(slot), (profile, slot, vfx) => profile.Set(slot, vfx),
                slot => archetype.EffectOverrides.Get(slot), (slot, vfx) => archetype.EffectOverrides.Set(slot, vfx),
                archetype.EffectOverrides.ClearVfx, new[] { "cameraShake", "shakeRange" }, "effect");

            GrenadeProjectile projectile = OpenProjectile(archetype);
            string note = projectile == null ? "Open the grenade's prefab to preview its effects (in Play mode, throw it instead)." : null;
            if (VfxPreview.DrawControls(ref vfxPreviewOn, ref vfxShown, GrenadeVfxProfile.Slots, archetype.Vfx, SpawnsAt, note, _vfx))
                SceneView.RepaintAll();
            if (projectile != null)
                DrawTrailPoint(projectile);
        }

        private static string SpawnsAt(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.GrenadeTrail => "Rides the projectile on its Trail point (the root when it has none).",
            WeaponVfxSlot.GrenadeBlast => "Spawns where it goes off, facing up out of the surface (shown at the prefab's root, as if on flat ground).",
            WeaponVfxSlot.GrenadeScorch => "Laid on the ground under the blast, at a random turn (shown flat at the root).",
            WeaponVfxSlot.GrenadeLingering => "Left where it went off for its lifetime (shown at the root).",
            _ => "",
        };

        /// <summary>The trail's placement: the projectile's Trail point, with a Scene handle.</summary>
        private void DrawTrailPoint(GrenadeProjectile projectile)
        {
            Transform point = VfxPreview.TrailPoint(projectile);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Trail point", "Where the trail rides on the projectile. Saved with the open prefab."), EditorStyles.boldLabel);
                if (point == null)
                {
                    if (GUILayout.Button(new GUIContent("Create", "Add a Trail point child at the root and use it."), EditorStyles.miniButton, GUILayout.Width(60f)))
                    {
                        var go = new GameObject("TrailPoint");
                        Undo.RegisterCreatedObjectUndo(go, "Create trail point");
                        go.transform.SetParent(projectile.transform, false);
                        var so = new SerializedObject(projectile);
                        so.FindProperty("trailPoint").objectReferenceValue = go.transform;
                        so.ApplyModifiedProperties();
                        trailHandle = true;
                        SceneView.RepaintAll();
                    }
                }
                else
                {
                    bool on = GUILayout.Toggle(trailHandle, new GUIContent("Handle", "Drag it in the Scene view (Move or Rotate tool)."), EditorStyles.miniButtonLeft, GUILayout.Width(60f));
                    if (on != trailHandle)
                    {
                        trailHandle = on;
                        SceneView.RepaintAll();
                    }

                    if (GUILayout.Button("Select", EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                        Selection.activeTransform = point;
                }
            }

            if (point == null)
            {
                EditorGUILayout.LabelField("None - the trail rides on the root.", EditorStyles.miniLabel);
                return;
            }

            EditorGUI.BeginChangeCheck();
            Vector3 position = EditorGUILayout.Vector3Field("Position", point.localPosition);
            Vector3 rotation = EditorGUILayout.Vector3Field("Rotation", point.localEulerAngles);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(point, "Move trail point");
                point.localPosition = position;
                point.localEulerAngles = rotation;
            }
        }

        private void TrailPointScene(GrenadeProjectile projectile)
        {
            Transform point = VfxPreview.TrailPoint(projectile);
            if (point == null)
                return;

            Handles.Label(point.position, "  Trail point", EditorStyles.miniBoldLabel);
            Quaternion rotation = Tools.pivotRotation == PivotRotation.Local ? point.rotation : Quaternion.identity;
            EditorGUI.BeginChangeCheck();
            if (Tools.current == Tool.Rotate)
            {
                Quaternion turned = Handles.RotationHandle(point.rotation, point.position);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(point, "Rotate trail point");
                    point.rotation = turned;
                }
            }
            else
            {
                Vector3 moved = Handles.PositionHandle(point.position, rotation);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(point, "Move trail point");
                    point.position = moved;
                }
            }
        }

        /// <summary>Plays the ticked effects on the open projectile (or nothing when the VFX tab isn't showing it).</summary>
        private void SyncVfx(GrenadeProjectile projectile)
        {
            if (!vfxPreviewOn || projectile == null)
            {
                _vfx.Clear();
                return;
            }

            var keep = new List<string>();
            foreach (WeaponVfxSlot slot in GrenadeVfxProfile.Slots)
            {
                WeaponVfx vfx = editing.Vfx(slot);
                if (vfx == null || !VfxPreview.IsShown(vfxShown, slot))
                    continue;
                string key = slot.ToString();
                keep.Add(key);
                WeaponVfxSlot at = slot;
                _vfx.Set(key, vfx, VfxPreview.SlotName(slot), (out Pose pose, out UnityEngine.SceneManagement.Scene scene) =>
                {
                    scene = projectile != null ? projectile.gameObject.scene : default;
                    return VfxPreview.GrenadeSpot(projectile, at, out pose);
                });
            }

            _vfx.Keep(keep);
            _vfx.DrawLabels();
        }

        // --- Test ---------------------------------------------------------------------------------

        private Vector3 _lastBlast;
        private float _lastBlastRadius;
        private double _lastBlastTime = -100;

        private void DrawTest(GrenadeArchetype archetype)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Test", EditorStyles.boldLabel);
                if (!Application.isPlaying)
                {
                    EditorGUILayout.LabelField("Enter Play mode to throw it from the Scene view camera.", EditorStyles.miniLabel);
                    return;
                }

                testSpeedScale = EditorGUILayout.Slider("Throw speed", testSpeedScale, 0f, 2f);
                using (new EditorGUI.DisabledScope(archetype.Projectile == null || SceneView.lastActiveSceneView == null))
                {
                    if (GUILayout.Button("Throw From Scene Camera"))
                        TestThrow(archetype);
                }
            }
        }

        private void TestThrow(GrenadeArchetype archetype)
        {
            Transform cam = SceneView.lastActiveSceneView.camera.transform;
            GrenadeStats stats = archetype.Stats;
            Vector3 direction = Quaternion.AngleAxis(-stats.throwAngle, cam.right) * cam.forward;
            Vector3 origin = cam.position + cam.forward * 0.5f;

            GrenadeProjectile projectile = Instantiate(archetype.Projectile, origin, Quaternion.LookRotation(direction));
            projectile.name = $"{archetype.name} (test)";
            projectile.Detonated += detonation =>
            {
                _lastBlast = detonation.Point;
                _lastBlastRadius = stats.radius;
                _lastBlastTime = EditorApplication.timeSinceStartup;
                SceneView.RepaintAll();

                string hits = detonation.Hits == null || detonation.Hits.Count == 0
                    ? "nothing"
                    : string.Join(", ", detonation.Hits.Select(h => h.Damage > 0f ? $"{h.Collider.name} ({h.Damage:0})" : h.FlashDuration > 0f ? $"{h.Collider.name} (flash {h.FlashDuration:0.0}s)" : h.Collider.name));
                Debug.Log($"Grenade Creator: {archetype.name} went off - hit {hits}.");
            };

            projectile.Launch(archetype, -1, null, direction * stats.throwSpeed * testSpeedScale, Random.onUnitSphere * stats.spin * Mathf.Deg2Rad,
                stats.fuseTime, authority: true, ~0, "HitBox");
        }

        private void OnSceneGUI(SceneView view)
        {
            // Both previews only show on this grenade's open prefab, never on whatever is selected.
            GrenadeProjectile open = tab == Tab.Edit && editing != null ? OpenProjectile(editing) : null;
            if (open != null && showRadius) // on every Edit sub tab
                DrawRadiusPreview(open.transform.position, editing.Stats);
            if (open != null && editSection == EditSection.Vfx && trailHandle)
                TrailPointScene(open);
            SyncVfx(open); // once on, it keeps playing on every sub tab

            // Show the last test blast's radius for a few seconds.
            double age = EditorApplication.timeSinceStartup - _lastBlastTime;
            if (age > 3.0)
                return;

            Handles.color = new Color(1f, 0.45f, 0.1f, (float)(1.0 - age / 3.0));
            Handles.DrawWireDisc(_lastBlast, Vector3.up, _lastBlastRadius);
            Handles.DrawWireDisc(_lastBlast, Vector3.right, _lastBlastRadius);
            Handles.DrawWireDisc(_lastBlast, Vector3.forward, _lastBlastRadius);
            view.Repaint();
        }

        /// <summary>An open prefab is saved with its stage; the asset itself (Play mode) right away.</summary>
        private static void SaveProjectile(GameObject prefab)
        {
            if (EditorUtility.IsPersistent(prefab))
                PrefabUtility.SavePrefabAsset(prefab);
            else
                EditorSceneManager.MarkSceneDirty(prefab.scene);
        }

        /// <summary>
        /// The blast as a see-through sphere with rings where the falloff curve puts damage at
        /// 75 / 50 / 25 % (labelled with the damage there), so radius and falloff can be judged
        /// against the level's scale.
        /// </summary>
        private static void DrawRadiusPreview(Vector3 centre, GrenadeStats stats)
        {
            float radius = stats.radius;
            Color colour = stats.payload switch
            {
                GrenadePayload.Smoke => new Color(0.75f, 0.75f, 0.75f),
                GrenadePayload.Flash => new Color(1f, 0.95f, 0.5f),
                _ => new Color(1f, 0.45f, 0.1f),
            };

            Color previous = Handles.color;
            if (Event.current.type == EventType.Repaint)
            {
                Handles.color = new Color(colour.r, colour.g, colour.b, 0.08f);
                Handles.SphereHandleCap(0, centre, Quaternion.identity, radius * 2f, EventType.Repaint);
            }

            Handles.color = new Color(colour.r, colour.g, colour.b, 0.9f);
            Handles.DrawWireDisc(centre, Vector3.up, radius, 2f);
            Handles.DrawWireDisc(centre, Vector3.right, radius);
            Handles.DrawWireDisc(centre, Vector3.forward, radius);

            string what = stats.payload switch
            {
                GrenadePayload.Smoke => "Smoke",
                GrenadePayload.Flash => $"Flash {stats.flashDuration:0.#}s at centre",
                _ => $"{stats.damage:0} damage at centre",
            };
            Handles.Label(centre + Vector3.up * radius, $"Radius {radius:0.#} m - {what}", EditorStyles.boldLabel);

            if (stats.payload != GrenadePayload.Smoke && stats.falloff != null)
            {
                foreach (float share in new[] { 0.75f, 0.5f, 0.25f })
                {
                    float at = DistanceWhereFalloffIs(stats.falloff, share);
                    if (at <= 0f || at >= 1f)
                        continue;
                    Handles.color = new Color(colour.r, colour.g, colour.b, 0.35f + share * 0.4f);
                    Handles.DrawWireDisc(centre, Vector3.up, radius * at);
                    string value = stats.payload == GrenadePayload.Flash ? $"{stats.flashDuration * share:0.#}s" : $"{stats.damage * share:0}";
                    Handles.Label(centre + Vector3.right * radius * at, $"{value} ({share:P0})", EditorStyles.miniLabel);
                }
            }

            Handles.color = previous;
        }

        /// <summary>The first distance (0-1 of the radius) where the falloff curve drops to <paramref name="share"/>.</summary>
        private static float DistanceWhereFalloffIs(AnimationCurve falloff, float share)
        {
            const int steps = 64;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                if (falloff.Evaluate(t) <= share)
                    return t;
            }

            return 1f;
        }

        // --- Pawn ---------------------------------------------------------------------------------

        private void DrawPawn()
        {
            EditorGUILayout.LabelField("Adds a Grenade Thrower next to the pawn's Weapon Firing, wires its camera, weapon and input, puts it in the weapon pose stack (so the gun lowers while throwing), adds an arc preview and - for networked pawns - Grenade Network Sync.", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();

            pawn = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Pawn prefab", "A character pawn prefab with Weapon Firing."), pawn, typeof(GameObject), false);
            editing = (GrenadeArchetype)EditorGUILayout.ObjectField(new GUIContent("Starting grenade", "Given on spawn (placeholder until loadouts). Optional."), editing, typeof(GrenadeArchetype), false);
            if (editing != null)
            {
                GrenadeThrower existing = pawn != null ? pawn.GetComponentInChildren<GrenadeThrower>(true) : null;
                int max = existing != null ? existing.MaxGrenades : 4;
                startingCount = EditorGUILayout.IntSlider(new GUIContent("Count", "Up to the pawn's carry limit (all grenade types together), set in the Character Creator's Inventory tab."), startingCount, 1, Mathf.Max(1, max));
            }

            string problem = PawnProblem();
            if (problem != null)
                EditorGUILayout.HelpBox(problem, MessageType.None);

            using (new EditorGUI.DisabledScope(problem != null))
            {
                bool has = pawn != null && pawn.GetComponentInChildren<GrenadeThrower>(true) != null;
                if (GUILayout.Button(has ? "Update Grenade Throwing" : "Add Grenade Throwing", GUILayout.Height(24f)))
                    SetUpPawn(AssetDatabase.GetAssetPath(pawn));
            }
        }

        private string PawnProblem()
        {
            if (pawn == null)
                return "Pick a pawn prefab.";
            if (!PrefabUtility.IsPartOfPrefabAsset(pawn))
                return "Pick the prefab asset (from the Project window), not a scene object.";
            if (pawn.GetComponentInChildren<WeaponFiring>(true) == null)
                return "This pawn has no Weapon Firing - set up weapons first.";
            return null;
        }

        private void SetUpPawn(string path)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var firing = root.GetComponentInChildren<WeaponFiring>(true);
                GameObject host = firing.gameObject;
                var firingSO = new SerializedObject(firing);

                if (!host.TryGetComponent(out GrenadeThrower thrower))
                    thrower = host.AddComponent<GrenadeThrower>();
                var so = new SerializedObject(thrower);
                SetIfEmpty(so, "switcher", firingSO.FindProperty("switcher").objectReferenceValue);
                SetIfEmpty(so, "firing", firing);
                SetIfEmpty(so, "reload", firingSO.FindProperty("reload").objectReferenceValue);
                SetIfEmpty(so, "aimCamera", firingSO.FindProperty("aimCamera").objectReferenceValue);
                SetIfEmpty(so, "aimStartDepth", firingSO.FindProperty("aimStartDepth").objectReferenceValue);
                so.FindProperty("collisionMask").intValue = firingSO.FindProperty("hitMask").intValue;
                so.FindProperty("characterTag").stringValue = firingSO.FindProperty("characterTag").stringValue;

                // Arc preview
                var trajectory = root.GetComponentInChildren<GrenadeTrajectory>(true);
                if (trajectory == null)
                {
                    var arc = new GameObject("GrenadeArc");
                    arc.transform.SetParent(host.transform, false);
                    var line = arc.AddComponent<LineRenderer>();
                    line.useWorldSpace = true;
                    line.widthMultiplier = 0.025f;
                    line.positionCount = 0;
                    line.numCapVertices = 2;
                    line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    line.receiveShadows = false;
                    line.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
                    line.colorGradient = new Gradient
                    {
                        colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.6f, 0.2f), 1f) },
                        alphaKeys = new[] { new GradientAlphaKey(0.2f, 0f), new GradientAlphaKey(0.9f, 1f) },
                    };
                    line.enabled = false;
                    trajectory = arc.AddComponent<GrenadeTrajectory>();
                    var arcSO = new SerializedObject(trajectory);
                    arcSO.FindProperty("line").objectReferenceValue = line;
                    arcSO.FindProperty("collisionMask").intValue = firingSO.FindProperty("hitMask").intValue;
                    arcSO.ApplyModifiedPropertiesWithoutUndo();
                }

                SetIfEmpty(so, "trajectory", trajectory);

                if (editing != null)
                {
                    SerializedProperty starting = so.FindProperty("startingGrenades");
                    int index = -1;
                    for (int i = 0; i < starting.arraySize; i++)
                    {
                        if (starting.GetArrayElementAtIndex(i).FindPropertyRelative("archetype").objectReferenceValue == editing)
                            index = i;
                    }

                    if (index < 0)
                    {
                        index = starting.arraySize;
                        starting.arraySize++;
                    }

                    SerializedProperty supply = starting.GetArrayElementAtIndex(index);
                    supply.FindPropertyRelative("archetype").objectReferenceValue = editing;
                    supply.FindPropertyRelative("count").intValue = startingCount;
                }

                so.ApplyModifiedPropertiesWithoutUndo();

                // Weapon lowers while throwing.
                var poseStack = root.GetComponentInChildren<WeaponPoseStack>(true);
                if (poseStack != null)
                {
                    var stackSO = new SerializedObject(poseStack);
                    SerializedProperty layers = stackSO.FindProperty("layers");
                    bool present = Enumerable.Range(0, layers.arraySize).Any(i => layers.GetArrayElementAtIndex(i).objectReferenceValue == thrower);
                    if (!present)
                    {
                        layers.arraySize++;
                        layers.GetArrayElementAtIndex(layers.arraySize - 1).objectReferenceValue = thrower;
                        stackSO.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                else
                {
                    Debug.LogWarning("Grenade Creator: no Weapon Pose Stack on the pawn - the weapon won't lower while throwing.", pawn);
                }

                // Networking, next to the weapon sync.
                var weaponSync = root.GetComponentInChildren<WeaponNetworkSync>(true);
                if (weaponSync != null)
                {
                    if (!weaponSync.TryGetComponent(out GrenadeNetworkSync sync))
                        sync = weaponSync.gameObject.AddComponent<GrenadeNetworkSync>();
                    var syncSO = new SerializedObject(sync);
                    syncSO.FindProperty("thrower").objectReferenceValue = thrower;
                    syncSO.ApplyModifiedPropertiesWithoutUndo();
                }

                // Input
                var input = root.GetComponentInChildren<CharacterInput>(true);
                if (input != null)
                {
                    var inputSO = new SerializedObject(input);
                    SetIfEmpty(inputSO, "grenadeAction", AssetDatabase.LoadAssetAtPath<InputAction>($"{InputActionsFolder}/InputAction-Grenade.asset"));
                    SetIfEmpty(inputSO, "grenadeCycleAction", AssetDatabase.LoadAssetAtPath<InputAction>($"{InputActionsFolder}/InputAction-GrenadeCycle.asset"));
                    inputSO.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"Grenade Creator: grenade throwing set up on {path}. Hold G (Right Bumper) to aim, release to throw; T (D-Pad Left) cycles grenade types.", pawn);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetIfEmpty(SerializedObject so, string field, Object value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property != null && property.objectReferenceValue == null && value != null)
                property.objectReferenceValue = value;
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
