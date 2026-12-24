using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.InputActions;
using Fate.Systems.Weapons;
using UnityEditor;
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
        [SerializeField] private bool showStats = true;
        [SerializeField] private bool showPhysics = true;
        [SerializeField] private bool showAudio = true;
        [SerializeField] private bool showVfx = true;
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
        }

        private void OnDisable()
        {
            EditorApplication.projectChanged -= Forget;
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        private void Forget() => _archetypes = null;

        private GrenadeArchetype[] Archetypes =>
            _archetypes ??= AssetDatabase.FindAssets("t:GrenadeArchetype")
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

            int current = System.Array.IndexOf(all, editing);
            int picked = EditorGUILayout.Popup("Grenade", current, all.Select(a => a.name).ToArray());
            if (picked != current && picked >= 0)
                editing = all[picked];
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

            WeaponCatalogs.Toggle(editing);

            var so = new SerializedObject(editing);
            DrawIdentity(so);
            DrawStats(so);
            so.ApplyModifiedProperties();

            DrawPhysics(editing);
            DrawEffects(editing);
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
                EditorGUILayout.PropertyField(so.FindProperty("finish"), new GUIContent("Finish", "Materials from the finish library, put on the projectile's finish slots when thrown."));
            }
        }

        private void DrawStats(SerializedObject so)
        {
            showStats = EditorGUILayout.BeginFoldoutHeaderGroup(showStats, "Stats");
            if (showStats)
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

            EditorGUILayout.EndFoldoutHeaderGroup();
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
            showPhysics = EditorGUILayout.BeginFoldoutHeaderGroup(showPhysics, "Projectile physics");
            if (showPhysics && archetype.Projectile != null)
            {
                GameObject prefab = archetype.Projectile.gameObject;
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
                        PrefabUtility.SavePrefabAsset(prefab);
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
                        PrefabUtility.SavePrefabAsset(prefab);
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

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        /// <summary>
        /// Same model as guns, in two sections: Audio (a grenade audio profile) and VFX (a grenade
        /// VFX profile), each with per-slot changes for this grenade only. The profiles' tuning
        /// numbers (sound ranges; camera shake) belong to the profile and are shared.
        /// </summary>
        private void DrawEffects(GrenadeArchetype archetype)
        {
            showAudio = EditorGUILayout.BeginFoldoutHeaderGroup(showAudio, "Audio");
            EditorGUILayout.EndFoldoutHeaderGroup();
            if (showAudio)
            {
                ProfileSectionGUI.Draw<GrenadeAudioProfile, WeaponSoundSlot, WeaponSoundCue>("Audio", archetype, "audioProfile", "GrenadeAudio_",
                    GrenadeAudioProfile.Slots, cue => cue.Slot,
                    (profile, slot) => profile.Get(slot), (profile, slot, cue) => profile.Set(slot, cue),
                    slot => archetype.EffectOverrides.Get(slot), (slot, cue) => archetype.EffectOverrides.Set(slot, cue),
                    archetype.EffectOverrides.ClearSounds, new[] { "bounceSoundMinSpeed", "detonationSoundRange" }, "sound");
            }

            showVfx = EditorGUILayout.BeginFoldoutHeaderGroup(showVfx, "VFX");
            EditorGUILayout.EndFoldoutHeaderGroup();
            if (showVfx)
            {
                ProfileSectionGUI.Draw<GrenadeVfxProfile, WeaponVfxSlot, WeaponVfx>("VFX", archetype, "vfxProfile", "GrenadeVfx_",
                    GrenadeVfxProfile.Slots, vfx => vfx.Slot,
                    (profile, slot) => profile.Get(slot), (profile, slot, vfx) => profile.Set(slot, vfx),
                    slot => archetype.EffectOverrides.Get(slot), (slot, vfx) => archetype.EffectOverrides.Set(slot, vfx),
                    archetype.EffectOverrides.ClearVfx, new[] { "cameraShake", "shakeRange" }, "effect");
            }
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

        // --- Pawn ---------------------------------------------------------------------------------

        private void DrawPawn()
        {
            EditorGUILayout.LabelField("Adds a Grenade Thrower next to the pawn's Weapon Firing, wires its camera, weapon and input, puts it in the weapon pose stack (so the gun lowers while throwing), adds an arc preview and - for networked pawns - Grenade Network Sync.", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();

            pawn = (GameObject)EditorGUILayout.ObjectField(new GUIContent("Pawn prefab", "A character pawn prefab with Weapon Firing."), pawn, typeof(GameObject), false);
            editing = (GrenadeArchetype)EditorGUILayout.ObjectField(new GUIContent("Starting grenade", "Given on spawn (placeholder until loadouts). Optional."), editing, typeof(GrenadeArchetype), false);
            if (editing != null)
                startingCount = EditorGUILayout.IntSlider("Count", startingCount, 1, Mathf.Max(1, editing.Stats.maxCarried));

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
