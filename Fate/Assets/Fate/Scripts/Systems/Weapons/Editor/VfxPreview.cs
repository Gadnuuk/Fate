using System;
using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// Plays <see cref="WeaponVfx"/> effects in the Scene view outside Play mode (and in it), where
    /// the game would spawn them - muzzle flash on the muzzle, casing at the casing port, a grenade's
    /// trail on its trail point - so placement and scale can be tuned without playing. Each effect is
    /// a hidden, never-saved copy that follows its spot every frame, is drawn at its VFX asset's
    /// scale (changes show at once) and replays on a loop. Particle systems are stepped by hand,
    /// since they don't run on their own outside Play mode.
    ///
    /// Shared by the Weapon Creator, the Character Creator's Weapon Preview and the Grenade Creator.
    /// A window calls <see cref="Set"/> for each effect it wants shown (from its Scene GUI, which
    /// runs every frame while effects play) and <see cref="Clear"/> when it stops showing them.
    /// </summary>
    internal sealed class VfxPreview
    {
        /// <summary>Where an effect goes this frame; false hides it (e.g. its prefab was closed).</summary>
        public delegate bool Placement(out Pose pose, out Scene scene);

        private sealed class Item
        {
            public WeaponVfx Vfx;
            public Placement Place;
            public string Label;
            public GameObject Prefab, Instance;
            public ParticleSystem[] RootParticles;
            public LineRenderer TracerLine;
            public float TracerLength;
            public float Scale = float.NaN;
            public double Started;
            public Pose Pose;
            public bool Placed;
        }

        private const float Gap = 0.5f;               // pause between replays
        private const float TracerShowTime = 0.35f;   // slowed down from the game's ~0.06 s so it can be seen
        private const float TracerRange = 25f;

        private readonly Dictionary<string, Item> _items = new();
        private double _lastTick;
        private bool _hooked;

        public bool Any => _items.Count > 0;

        /// <summary>Shows <paramref name="vfx"/> under <paramref name="key"/> at <paramref name="place"/>, from now on.</summary>
        public void Set(string key, WeaponVfx vfx, string label, Placement place)
        {
            if (vfx == null || place == null)
            {
                Remove(key);
                return;
            }

            if (!_items.TryGetValue(key, out Item item))
                _items[key] = item = new Item();
            if (item.Vfx != vfx)
            {
                Destroy(item);
                item.Vfx = vfx;
            }

            item.Place = place;
            item.Label = label;
            Hook(true);
        }

        /// <summary>Stops showing every key not in <paramref name="keep"/>.</summary>
        public void Keep(ICollection<string> keep)
        {
            foreach (string key in _items.Keys.Where(k => !keep.Contains(k)).ToList())
                Remove(key);
        }

        public void Remove(string key)
        {
            if (!_items.TryGetValue(key, out Item item))
                return;
            Destroy(item);
            _items.Remove(key);
            if (_items.Count == 0)
                Hook(false);
            SceneView.RepaintAll();
        }

        public void Clear()
        {
            if (_items.Count == 0)
                return;
            foreach (Item item in _items.Values)
                Destroy(item);
            _items.Clear();
            Hook(false);
            SceneView.RepaintAll();
        }

        /// <summary>Starts every effect over.</summary>
        public void Replay()
        {
            foreach (Item item in _items.Values)
                Restart(item);
        }

        /// <summary>Labels each playing effect in the Scene view (call from a Scene GUI).</summary>
        public void DrawLabels()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            foreach (Item item in _items.Values)
            {
                if (item.Instance == null || !item.Placed)
                    continue;
                Handles.color = new Color(1f, 0.85f, 0.3f);
                Handles.DrawWireDisc(item.Pose.position, SceneView.currentDrawingSceneView != null ? SceneView.currentDrawingSceneView.camera.transform.forward : Vector3.up,
                    HandleUtility.GetHandleSize(item.Pose.position) * 0.04f);
                Handles.Label(item.Pose.position, $"  {item.Label} ×{item.Vfx.Scale:0.##}", EditorStyles.miniLabel);
            }
        }

        // --- Playing ------------------------------------------------------------------------------

        private void Hook(bool on)
        {
            if (on == _hooked)
                return;
            _hooked = on;
            if (on)
            {
                _lastTick = EditorApplication.timeSinceStartup;
                EditorApplication.update += Tick;
                AssemblyReloadEvents.beforeAssemblyReload += Clear;
                EditorApplication.playModeStateChanged += HandlePlayMode;
            }
            else
            {
                EditorApplication.update -= Tick;
                AssemblyReloadEvents.beforeAssemblyReload -= Clear;
                EditorApplication.playModeStateChanged -= HandlePlayMode;
            }
        }

        // The copies live in a scene that's about to be swapped out.
        private void HandlePlayMode(PlayModeStateChange change) => Clear();

        private void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Clamp((float)(now - _lastTick), 0f, 0.1f);
            _lastTick = now;

            foreach (Item item in _items.Values)
            {
                item.Placed = false;
                if (item.Vfx == null || !item.Place(out Pose pose, out Scene scene) || !scene.IsValid())
                {
                    Destroy(item);
                    continue;
                }

                if (item.Instance == null && !Create(item, scene))
                    continue;
                if (item.Instance.scene != scene)
                    SceneManager.MoveGameObjectToScene(item.Instance, scene);

                item.Pose = pose;
                item.Placed = true;
                item.Instance.transform.SetPositionAndRotation(pose.position, pose.rotation);

                if (!Mathf.Approximately(item.Scale, item.Vfx.Scale))
                {
                    item.Scale = item.Vfx.Scale;
                    WeaponVfxScaler.Bind(item.Instance, item.Vfx);
                }

                float age = (float)(now - item.Started);
                if (age > Cycle(item))
                {
                    Restart(item);
                    age = 0f;
                }
                else
                {
                    foreach (ParticleSystem particles in item.RootParticles)
                        if (particles != null)
                            particles.Simulate(dt, true, false, false);
                }

                if (item.TracerLine != null)
                    PlaceTracer(item, pose, age);
            }

            SceneView.RepaintAll();
        }

        private static float Cycle(Item item) =>
            item.TracerLine != null ? TracerShowTime + Gap : Mathf.Max(item.Vfx.Lifetime, 0.3f) + Gap;

        private bool Create(Item item, Scene scene)
        {
            item.Prefab = item.Vfx.PickPrefab();
            if (item.Prefab == null)
                return false;

            GameObject instance = Object.Instantiate(item.Prefab);
            instance.name = $"[VFX preview] {item.Vfx.name}";
            SceneManager.MoveGameObjectToScene(instance, scene);
            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                t.gameObject.hideFlags = HideFlags.HideAndDontSave;

            // Only looks: nothing here should move, collide or run its own logic (in Play mode).
            foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>(true))
                body.isKinematic = true;
            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (MonoBehaviour behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
                behaviour.enabled = false;

            item.Instance = instance;
            item.RootParticles = instance.GetComponentsInChildren<ParticleSystem>(true)
                .Where(p => p.transform.parent == null || p.transform.parent.GetComponentInParent<ParticleSystem>(true) == null)
                .ToArray();

            if (item.Prefab.TryGetComponent(out WeaponTracer tracer))
            {
                item.TracerLine = instance.GetComponent<LineRenderer>();
                item.TracerLength = new SerializedObject(tracer).FindProperty("streakLength")?.floatValue ?? 6f;
                item.TracerLine.positionCount = 2;
                item.TracerLine.useWorldSpace = true;
            }

            item.Scale = float.NaN;
            Restart(item);
            return true;
        }

        private static void Restart(Item item)
        {
            item.Started = EditorApplication.timeSinceStartup;
            if (item.RootParticles == null)
                return;
            foreach (ParticleSystem particles in item.RootParticles)
                if (particles != null)
                    particles.Simulate(0f, true, true, false);
        }

        /// <summary>The tracer's streak flying from the muzzle straight ahead, slowed down.</summary>
        private static void PlaceTracer(Item item, Pose muzzle, float age)
        {
            LineRenderer line = item.TracerLine;
            line.enabled = age <= TracerShowTime;
            float t = Mathf.Clamp01(age / TracerShowTime);
            float head = Mathf.Lerp(Mathf.Min(item.TracerLength, TracerRange), TracerRange, t);
            float tail = Mathf.Max(0f, head - item.TracerLength);
            Vector3 forward = muzzle.rotation * Vector3.forward;
            line.SetPosition(0, muzzle.position + forward * tail);
            line.SetPosition(1, muzzle.position + forward * head);
        }

        private static void Destroy(Item item)
        {
            if (item.Instance != null)
                Object.DestroyImmediate(item.Instance);
            item.Instance = null;
            item.RootParticles = null;
            item.TracerLine = null;
            item.Placed = false;
        }

        // --- Where the game puts them -------------------------------------------------------------

        /// <summary>How far in front of the muzzle the impact effects are shown, on a pretend wall.</summary>
        internal const float ImpactDistance = 1.5f;

        /// <summary>The spot the game spawns a gun effect at, on <paramref name="model"/>.</summary>
        internal static bool WeaponSpot(WeaponModel model, WeaponVfxSlot slot, out Pose pose)
        {
            pose = default;
            if (model == null)
                return false;
            Transform muzzle = model.Muzzle;
            Vector3 forward = muzzle.forward;
            switch (slot)
            {
                case WeaponVfxSlot.MuzzleFlash:
                case WeaponVfxSlot.Tracer:
                    pose = new Pose(muzzle.position, muzzle.rotation);
                    return true;
                case WeaponVfxSlot.Casing:
                    if (model.CasingPort == null)
                        return false;
                    pose = new Pose(model.CasingPort.position, model.CasingPort.rotation);
                    return true;
                case WeaponVfxSlot.SurfaceImpact:
                case WeaponVfxSlot.FleshImpact:
                {
                    // Like a hit on a wall facing the gun; flesh a little to the side so both can show.
                    Vector3 side = slot == WeaponVfxSlot.FleshImpact ? muzzle.right * 0.4f : Vector3.zero;
                    pose = new Pose(muzzle.position + forward * ImpactDistance + side, Quaternion.FromToRotation(Vector3.up, -forward));
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>The pretend wall the impact effects are shown on.</summary>
        internal static void DrawImpactWall(WeaponModel model)
        {
            if (model == null)
                return;
            Transform muzzle = model.Muzzle;
            Vector3 centre = muzzle.position + muzzle.forward * ImpactDistance + muzzle.right * 0.2f;
            Quaternion facing = Quaternion.LookRotation(-muzzle.forward, Vector3.up);
            Vector3 right = facing * Vector3.right * 0.5f, up = facing * Vector3.up * 0.35f;
            Handles.color = new Color(1f, 1f, 1f, 0.35f);
            Handles.DrawPolyLine(centre - right - up, centre + right - up, centre + right + up, centre - right + up, centre - right - up);
            Handles.Label(centre + up, "Impact preview (pretend wall)", EditorStyles.miniLabel);
        }

        /// <summary>The spot the game spawns a grenade effect at: the trail on its trail point, the rest where it goes off.</summary>
        internal static bool GrenadeSpot(GrenadeProjectile projectile, WeaponVfxSlot slot, out Pose pose)
        {
            pose = default;
            if (projectile == null)
                return false;
            Transform root = projectile.transform;
            switch (slot)
            {
                case WeaponVfxSlot.GrenadeTrail:
                {
                    Transform point = TrailPoint(projectile) ?? root;
                    pose = new Pose(point.position, point.rotation);
                    return true;
                }
                case WeaponVfxSlot.GrenadeBlast:
                case WeaponVfxSlot.GrenadeLingering:
                    pose = new Pose(root.position, Quaternion.identity); // as if it went off on flat ground
                    return true;
                case WeaponVfxSlot.GrenadeScorch:
                    pose = new Pose(root.position + Vector3.up * 0.01f, Quaternion.identity);
                    return true;
                default:
                    return false;
            }
        }

        internal static Transform TrailPoint(GrenadeProjectile projectile) =>
            projectile == null ? null : new SerializedObject(projectile).FindProperty("trailPoint").objectReferenceValue as Transform;

        // --- Window controls ----------------------------------------------------------------------

        private static readonly Dictionary<WeaponVfxSlot, string> SlotNames = new()
        {
            { WeaponVfxSlot.MuzzleFlash, "Muzzle flash" }, { WeaponVfxSlot.Casing, "Casing" }, { WeaponVfxSlot.Tracer, "Tracer" },
            { WeaponVfxSlot.SurfaceImpact, "Surface impact" }, { WeaponVfxSlot.FleshImpact, "Flesh impact" },
            { WeaponVfxSlot.GrenadeTrail, "Trail" }, { WeaponVfxSlot.GrenadeBlast, "Blast" },
            { WeaponVfxSlot.GrenadeScorch, "Scorch" }, { WeaponVfxSlot.GrenadeLingering, "Lingering" },
        };

        internal static string SlotName(WeaponVfxSlot slot) => SlotNames.TryGetValue(slot, out string name) ? name : slot.ToString();

        internal static bool IsShown(int mask, WeaponVfxSlot slot) => (mask & (1 << (int)slot)) != 0;

        internal static int Bits(params WeaponVfxSlot[] slots) => slots.Aggregate(0, (mask, slot) => mask | (1 << (int)slot));

        /// <summary>
        /// The preview controls: Off / On, Replay, and per effect a show toggle, its scale (on the
        /// shared VFX asset) and where it spawns. <paramref name="note"/> explains why it can't show
        /// (null when it can). Returns true when anything changed.
        /// </summary>
        internal static bool DrawControls(ref bool on, ref int shown, IReadOnlyList<WeaponVfxSlot> slots, Func<WeaponVfxSlot, WeaponVfx> resolve,
            Func<WeaponVfxSlot, string> spawnsAt, string note, VfxPreview preview)
        {
            bool changed = false;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent("Preview in Scene", "Plays the effects where the game spawns them, on a loop, so placement and scale can be tuned outside Play mode."), EditorStyles.boldLabel);
                    using (new EditorGUI.DisabledScope(note != null))
                    {
                        int picked = GUILayout.Toolbar(on ? 1 : 0, new[] { "Off", "On" }, EditorStyles.miniButton, GUILayout.Width(90f));
                        if ((picked == 1) != on)
                        {
                            on = picked == 1;
                            changed = true;
                        }

                        using (new EditorGUI.DisabledScope(!on || !preview.Any))
                        {
                            if (GUILayout.Button("Replay", EditorStyles.miniButton, GUILayout.Width(60f)))
                                preview.Replay();
                        }
                    }
                }

                if (note != null)
                {
                    EditorGUILayout.LabelField(note, EditorStyles.wordWrappedMiniLabel);
                    return changed;
                }

                foreach (WeaponVfxSlot slot in slots)
                {
                    WeaponVfx vfx = resolve(slot);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(vfx == null))
                        {
                            bool isShown = IsShown(shown, slot) && vfx != null;
                            bool show = EditorGUILayout.ToggleLeft(new GUIContent(SlotName(slot), spawnsAt(slot)), isShown, GUILayout.Width(110f));
                            if (vfx != null && show != isShown)
                            {
                                shown ^= 1 << (int)slot;
                                changed = true;
                            }
                        }

                        if (vfx == null)
                        {
                            EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                            continue;
                        }

                        var so = new SerializedObject(vfx);
                        SerializedProperty scale = so.FindProperty("scale");
                        EditorGUI.BeginChangeCheck();
                        float value = EditorGUILayout.Slider(GUIContent.none, scale.floatValue, WeaponVfx.MinScale, WeaponVfx.MaxScale);
                        if (EditorGUI.EndChangeCheck())
                        {
                            scale.floatValue = value;
                            so.ApplyModifiedProperties();
                        }

                        if (GUILayout.Button(new GUIContent("Asset", $"Select {vfx.name} - its scale is shared by everything using this effect."), EditorStyles.miniButton, GUILayout.Width(44f)))
                        {
                            Selection.activeObject = vfx;
                            EditorGUIUtility.PingObject(vfx);
                        }
                    }
                }

                EditorGUILayout.LabelField("Scale is on the VFX asset, shared by everything using that effect. Placement is the socket it spawns at (hover a name to see which).", EditorStyles.wordWrappedMiniLabel);
            }

            return changed;
        }
    }
}
