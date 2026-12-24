using System;
using System.Collections.Generic;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// The points on a <see cref="WeaponModel"/> (grips, muzzle, casing port, magazine, bolt, the
    /// fitted optic and its sight): a list with numbers and Handle toggles, and Scene view dots and
    /// move/rotate handles. Shared by the Character Creator (on a gun in a character's hand, writing
    /// through to the prefab) and the Weapon Creator (on the open weapon prefab).
    ///
    /// Handles act on one shown model; every edit is written to all the given targets (the shown
    /// one, the prefab asset, other spawned copies) by each target's own references, so copies
    /// stay in step. Prefab assets that changed are saved when the drag ends.
    /// </summary>
    internal sealed class WeaponModelHandles
    {
        internal const string OpticKey = "optic", SightKey = "sight";

        internal readonly struct Point
        {
            public readonly string Key, Label, ObjectName;
            public readonly bool Creatable;
            public readonly Color Color;

            public Point(string key, string label, string objectName, bool creatable, Color color)
            {
                Key = key;
                Label = label;
                ObjectName = objectName;
                Creatable = creatable;
                Color = color;
            }
        }

        private static readonly Color GripColor = new(1f, 0.6f, 0.2f), FiringColor = new(1f, 0.35f, 0.35f),
            PartColor = new(0.75f, 0.75f, 0.75f), SightColor = new(0.4f, 1f, 0.6f);

        /// <summary>Every point; the key is the <see cref="WeaponModel"/> field (or optic / sight).</summary>
        internal static readonly Point[] Points =
        {
            new("rightHandGrip", "Right grip", "RightHandGrip", true, GripColor),
            new("leftHandGrip", "Left grip", "LeftHandGrip", true, GripColor),
            new("rightHandguardGrip", "Right handguard", "RightHandguardGrip", true, GripColor),
            new("leftHandguardGrip", "Left handguard", "LeftHandguardGrip", true, GripColor),
            new(OpticKey, "Optic", "Optic", false, SightColor),
            new(SightKey, "Sight", "Sight", true, SightColor),
            new("muzzle", "Muzzle", "Muzzle", true, FiringColor),
            new("casingPort", "Casing port", "CasingPort", true, FiringColor),
            new("magazine", "Magazine", "Magazine", false, PartColor),
            new("bolt", "Bolt", "Bolt", false, PartColor),
        };

        /// <summary>Grip points share one axis convention (see <see cref="WeaponModel"/>), drawn as RGB axes.</summary>
        internal static bool IsGrip(string key) => key.EndsWith("Grip", StringComparison.Ordinal);

        internal const string GripAxesHelp = "Grip axes: origin at the palm centre, blue +Z toward the muzzle, green +Y up the grip (tilted with any rake), red +X the gun's right. Same for both hands - the body profile handles which hand.";

        private readonly HashSet<GameObject> _assetsToSave = new();

        /// <summary>The point being dragged (a key from <see cref="Points"/>), or null.</summary>
        public string Selected { get; set; }

        /// <summary>Show clickable dots on the points that aren't selected.</summary>
        public bool ShowDots { get; set; } = true;

        /// <summary>Which optic the optic / sight points are (by name; empty = the first).</summary>
        public string Optic { get; set; }

        /// <summary>Offer Create / Use Selection for missing points (on an editable prefab).</summary>
        public bool CanCreate { get; set; }

        /// <summary>Raised when a point is picked (in the list or the Scene view).</summary>
        public event Action Picked;

        // --- Lookup -------------------------------------------------------------------------------

        /// <summary>The transform for <paramref name="key"/> on <paramref name="model"/>, or null.</summary>
        public static Transform Resolve(WeaponModel model, string key, string optic)
        {
            if (model == null)
                return null;

            var so = new SerializedObject(model);
            int index = OpticIndex(so, optic);
            switch (key)
            {
                case OpticKey:
                    return index >= 0 ? OpticElement(so, index).FindPropertyRelative("root").objectReferenceValue as Transform : null;
                case SightKey:
                {
                    Object sight = index >= 0
                        ? OpticElement(so, index).FindPropertyRelative("sight").objectReferenceValue
                        : so.FindProperty("sights") is { arraySize: > 0 } sights ? sights.GetArrayElementAtIndex(0).objectReferenceValue : null;
                    return sight is Component c ? c.transform : null;
                }
                default:
                    return so.FindProperty(key)?.objectReferenceValue as Transform;
            }
        }

        /// <summary>Index of the optic called <paramref name="name"/> (the first if not found), or -1 without optics.</summary>
        public static int OpticIndex(SerializedObject model, string name)
        {
            SerializedProperty optics = model.FindProperty("optics");
            if (optics == null || optics.arraySize == 0)
                return -1;

            for (int i = 0; i < optics.arraySize; i++)
            {
                if (optics.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name)
                    return i;
            }

            return 0;
        }

        private static SerializedProperty OpticElement(SerializedObject model, int index) =>
            model.FindProperty("optics").GetArrayElementAtIndex(index);

        /// <summary>
        /// A starting spot for a point, from the model's mesh bounds (assumes the barrel points
        /// along +Z and up is +Y - true for the current guns). Relative to the model root.
        /// </summary>
        public static Vector3 DefaultLocalPosition(WeaponModel model, string key)
        {
            Bounds b = LocalBounds(model);
            Vector3 c = b.center, e = b.extents;
            return key switch
            {
                "rightHandGrip" => c + new Vector3(0f, -0.4f * e.y, -0.35f * e.z),
                "leftHandGrip" => c + new Vector3(0f, -0.3f * e.y, 0.35f * e.z),
                "rightHandguardGrip" => c + new Vector3(0f, 0f, 0.25f * e.z),
                "leftHandguardGrip" => c + new Vector3(0f, 0f, 0.5f * e.z),
                "muzzle" => new Vector3(c.x, c.y + 0.2f * e.y, b.max.z),
                "casingPort" => new Vector3(b.max.x, c.y + 0.2f * e.y, c.z),
                SightKey => new Vector3(c.x, b.max.y + 0.02f, c.z - 0.2f * e.z),
                _ => c,
            };
        }

        private static Bounds LocalBounds(WeaponModel model)
        {
            Transform root = model.transform;
            bool any = false;
            var bounds = new Bounds();
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Bounds world = renderer.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = root.InverseTransformPoint(corner);
                    if (any) bounds.Encapsulate(local); else bounds = new Bounds(local, Vector3.zero);
                    any = true;
                }
            }

            return any ? bounds : new Bounds(Vector3.zero, Vector3.one * 0.2f);
        }

        // --- Writing ------------------------------------------------------------------------------

        /// <summary>Sets a point's local pose on every target (and an optic's fitted pose, when it has one).</summary>
        public void WritePoint(IEnumerable<WeaponModel> targets, string key, Vector3 localPosition, Quaternion localRotation)
        {
            foreach (WeaponModel target in targets)
            {
                Transform t = Resolve(target, key, Optic);
                if (t == null)
                    continue;

                Undo.RecordObject(t, "Move weapon point");
                t.SetLocalPositionAndRotation(localPosition, localRotation);
                MarkChanged(t);

                if (key != OpticKey)
                    continue;

                var so = new SerializedObject(target);
                int index = OpticIndex(so, Optic);
                SerializedProperty optic = OpticElement(so, index);
                if (!optic.FindPropertyRelative("setPose").boolValue)
                    continue;
                optic.FindPropertyRelative("position").vector3Value = localPosition;
                optic.FindPropertyRelative("rotation").vector3Value = localRotation.eulerAngles;
                so.ApplyModifiedProperties();
                MarkChanged(target);
            }
        }

        /// <summary>Changes serialized fields on every target model (one SerializedObject each).</summary>
        public void EditFields(IEnumerable<WeaponModel> targets, Action<SerializedObject> change)
        {
            foreach (WeaponModel target in targets)
            {
                if (target == null)
                    continue;
                var so = new SerializedObject(target);
                change(so);
                if (so.ApplyModifiedProperties())
                    MarkChanged(target);
            }
        }

        private void MarkChanged(Object changed)
        {
            if (!EditorUtility.IsPersistent(changed))
                return;
            EditorUtility.SetDirty(changed);
            if (changed is Component c)
                _assetsToSave.Add(c.transform.root.gameObject);
        }

        /// <summary>Saves prefab assets changed through the targets.</summary>
        public void FlushSaves()
        {
            foreach (GameObject asset in _assetsToSave)
            {
                if (asset != null)
                    PrefabUtility.SavePrefabAsset(asset);
            }

            _assetsToSave.Clear();
        }

        /// <summary>Points <paramref name="key"/> on <paramref name="model"/> at <paramref name="t"/> (an editable model).</summary>
        public void Assign(WeaponModel model, string key, Transform t)
        {
            var so = new SerializedObject(model);
            int index = OpticIndex(so, Optic);
            switch (key)
            {
                case OpticKey:
                    if (index < 0)
                        return;
                    OpticElement(so, index).FindPropertyRelative("root").objectReferenceValue = t;
                    break;
                case SightKey:
                {
                    if (!t.TryGetComponent(out WeaponSightPoint sight))
                        sight = Undo.AddComponent<WeaponSightPoint>(t.gameObject);
                    if (index >= 0)
                    {
                        OpticElement(so, index).FindPropertyRelative("sight").objectReferenceValue = sight;
                    }
                    else
                    {
                        SerializedProperty sights = so.FindProperty("sights");
                        if (sights.arraySize == 0)
                            sights.arraySize = 1;
                        sights.GetArrayElementAtIndex(0).objectReferenceValue = sight;
                    }
                    break;
                }
                default:
                    so.FindProperty(key).objectReferenceValue = t;
                    break;
            }

            so.ApplyModifiedProperties();
        }

        private void Create(WeaponModel model, Point point)
        {
            var go = new GameObject(point.ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Create weapon point");
            go.transform.SetParent(model.transform, false);
            go.transform.localPosition = DefaultLocalPosition(model, point.Key);
            Assign(model, point.Key, go.transform);
            Select(point.Key);
        }

        private void Select(string key)
        {
            Selected = key;
            Picked?.Invoke();
            SceneView.RepaintAll();
        }

        // --- GUI ----------------------------------------------------------------------------------

        /// <summary>
        /// One row per point: Handle toggle and local position / rotation fields (edits go to all
        /// targets); missing points offer Create / Use Selection when <see cref="CanCreate"/>.
        /// </summary>
        public void DrawList(WeaponModel shown, IReadOnlyList<WeaponModel> targets)
        {
            EditorGUILayout.LabelField(GripAxesHelp, EditorStyles.wordWrappedMiniLabel);
            bool hasOptics = shown != null && shown.Optics.Count > 0;
            foreach (Point point in Points)
            {
                if (point.Key == OpticKey && !hasOptics)
                    continue;

                Transform t = Resolve(shown, point.Key, Optic);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(point.Label, Selected == point.Key ? EditorStyles.boldLabel : EditorStyles.label, GUILayout.Width(110f));
                    if (t == null)
                    {
                        EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel, GUILayout.Width(50f));
                        if (CanCreate)
                        {
                            if (point.Creatable && GUILayout.Button(new GUIContent("Create", "Add it at a guessed spot, then drag it into place."), EditorStyles.miniButtonLeft))
                                Create(shown, point);
                            using (new EditorGUI.DisabledScope(!IsPartOf(Selection.activeTransform, shown)))
                            {
                                if (GUILayout.Button(new GUIContent("Use Selection", "Use the object selected in this prefab."), point.Creatable ? EditorStyles.miniButtonRight : EditorStyles.miniButton))
                                    Assign(shown, point.Key, Selection.activeTransform);
                            }
                        }

                        GUILayout.FlexibleSpace();
                        continue;
                    }

                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Ping", EditorStyles.miniButtonLeft, GUILayout.Width(40f)))
                        EditorGUIUtility.PingObject(t);
                    if (IsGrip(point.Key) && GUILayout.Button(new GUIContent("Square", "Line the grip's axes up with the gun's (no rake), keeping its position. Moves the hand on every body."), EditorStyles.miniButtonMid, GUILayout.Width(50f)))
                    {
                        Quaternion local = t.parent != null ? Quaternion.Inverse(t.parent.rotation) * shown.transform.rotation : shown.transform.rotation;
                        WritePoint(targets, point.Key, t.localPosition, local);
                        FlushSaves();
                    }
                    bool on = GUILayout.Toggle(Selected == point.Key, "Handle", EditorStyles.miniButtonRight, GUILayout.Width(60f));
                    if (on != (Selected == point.Key))
                        Select(on ? point.Key : null);
                }

                if (t == null)
                    continue;

                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 position = EditorGUILayout.Vector3Field("Position", t.localPosition);
                    Vector3 rotation = EditorGUILayout.Vector3Field("Rotation", t.localEulerAngles);
                    if (EditorGUI.EndChangeCheck())
                    {
                        WritePoint(targets, point.Key, position, Quaternion.Euler(rotation));
                        FlushSaves();
                    }
                }
            }
        }

        private static bool IsPartOf(Transform t, WeaponModel model) =>
            t != null && model != null && t != model.transform && t.IsChildOf(model.transform);

        /// <summary>Dots on the points and the handle for the selected one, on <paramref name="shown"/>.</summary>
        public void SceneGUI(WeaponModel shown, IReadOnlyList<WeaponModel> targets)
        {
            if (shown == null)
                return;

            Color previous = Handles.color;
            bool hasOptics = shown.Optics.Count > 0;
            foreach (Point point in Points)
            {
                if (point.Key == OpticKey && !hasOptics)
                    continue;

                Transform t = Resolve(shown, point.Key, Optic);
                if (t == null || !t.gameObject.activeInHierarchy && point.Key != OpticKey)
                    continue;

                Handles.color = point.Color;
                if (point.Key == Selected)
                {
                    DrawHandle(t, point, targets);
                    continue;
                }

                if (!ShowDots)
                    continue;

                float size = HandleUtility.GetHandleSize(t.position) * 0.04f;
                if (IsGrip(point.Key))
                {
                    DrawAxes(t.position, t.rotation, size * 4f, false);
                    Handles.color = point.Color;
                }
                if (Handles.Button(t.position, Quaternion.identity, size, size * 1.6f, Handles.SphereHandleCap))
                    Select(point.Key);
                Handles.Label(t.position + Vector3.up * size * 1.5f, point.Label, EditorStyles.miniLabel);
            }

            Handles.color = previous;

            if (GUIUtility.hotControl == 0 && _assetsToSave.Count > 0)
                FlushSaves();
        }

        /// <summary>Red/green/blue lines along a grip's X/Y/Z, optionally labelled with what each should point at.</summary>
        private static void DrawAxes(Vector3 position, Quaternion rotation, float length, bool labels)
        {
            (Vector3 axis, Color color, string label)[] axes =
            {
                (Vector3.right, Handles.xAxisColor, "+X gun's right"),
                (Vector3.up, Handles.yAxisColor, "+Y up the grip"),
                (Vector3.forward, Handles.zAxisColor, "+Z muzzle"),
            };
            foreach ((Vector3 axis, Color color, string label) in axes)
            {
                Vector3 end = position + rotation * axis * length;
                Handles.color = color;
                Handles.DrawAAPolyLine(labels ? 4f : 2f, position, end);
                if (labels)
                    Handles.Label(end, label, EditorStyles.miniLabel);
            }
        }

        private void DrawHandle(Transform t, Point point, IReadOnlyList<WeaponModel> targets)
        {
            Vector3 position = t.position;
            Quaternion rotation = t.rotation;

            // Which way the point faces matters for the muzzle and sight: show it. Grips show all
            // three axes, since every grip must follow the same convention.
            if (IsGrip(point.Key))
            {
                DrawAxes(position, rotation, HandleUtility.GetHandleSize(position) * 0.6f, true);
                Handles.color = point.Color;
            }
            else
            {
                Handles.DrawLine(position, position + rotation * Vector3.forward * HandleUtility.GetHandleSize(position) * 0.5f);
            }

            EditorGUI.BeginChangeCheck();
            if (Tools.current == Tool.Rotate)
                rotation = Handles.RotationHandle(rotation, position);
            else
                position = Handles.PositionHandle(position, Tools.pivotRotation == PivotRotation.Local ? rotation : Quaternion.identity);
            Handles.Label(position + Vector3.up * HandleUtility.GetHandleSize(position) * 0.2f, point.Label);

            if (!EditorGUI.EndChangeCheck())
                return;

            Transform parent = t.parent;
            Vector3 localPosition = parent != null ? parent.InverseTransformPoint(position) : position;
            Quaternion localRotation = parent != null ? Quaternion.Inverse(parent.rotation) * rotation : rotation;
            WritePoint(targets, point.Key, localPosition, localRotation);
        }
    }
}
