using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>
        /// While aiming down sights the sight is held on the eye, so dragging it would fight the
        /// aim solve. Its handle is then shown but not draggable (move the gun instead).
        /// </summary>
        public bool SightFixedToEye { get; set; }

        /// <summary>List the optic and sight sockets in <see cref="DrawList"/> (off where a separate Optics view edits them).</summary>
        public bool IncludeOptics { get; set; } = true;

        /// <summary>Whether <paramref name="key"/> is the optic or its sight.</summary>
        internal static bool IsOpticSocket(string key) => key is OpticKey or SightKey;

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
            {
                KeepOriginal(c.transform.root.gameObject);
                _assetsToSave.Add(c.transform.root.gameObject);
            }
        }

        // --- Originals (for Discard) --------------------------------------------------------------
        //
        // Edits to a gun's prefab asset are saved as soon as a drag ends, so "the last saved state"
        // would always be now. Instead, the prefab file is copied aside the first time these handles
        // change it in an editor session, and Discard puts that copy back. The copies live in
        // Library (so they survive recompiles) and are cleared when Unity starts.

        private const string OriginalsFolder = "Library/FateWeaponOriginals";
        private const string OriginalsSessionKey = "Fate.WeaponModelHandles.OriginalsReady";

        private static string OriginalPath(string assetPath)
        {
            if (!SessionState.GetBool(OriginalsSessionKey, false))
            {
                SessionState.SetBool(OriginalsSessionKey, true);
                if (System.IO.Directory.Exists(OriginalsFolder))
                    System.IO.Directory.Delete(OriginalsFolder, true);
            }

            return $"{OriginalsFolder}/{AssetDatabase.AssetPathToGUID(assetPath)}";
        }

        private static void KeepOriginal(GameObject prefabAsset)
        {
            string path = AssetDatabase.GetAssetPath(prefabAsset);
            if (string.IsNullOrEmpty(path))
                return;
            string original = OriginalPath(path);
            if (System.IO.File.Exists(original))
                return;
            System.IO.Directory.CreateDirectory(OriginalsFolder);
            System.IO.File.Copy(path, original); // still the saved file: this runs before the save
        }

        /// <summary>Whether <paramref name="model"/>'s prefab was changed through these handles this editor session.</summary>
        public static bool HasOriginal(WeaponModel model)
        {
            string path = model != null ? AssetDatabase.GetAssetPath(model) : null;
            return !string.IsNullOrEmpty(path) && System.IO.File.Exists(OriginalPath(path));
        }

        /// <summary>Puts <paramref name="model"/>'s prefab back to how it was before this session's first edit. False if there was nothing to restore.</summary>
        public bool RestoreOriginal(WeaponModel model)
        {
            string path = model != null ? AssetDatabase.GetAssetPath(model) : null;
            if (string.IsNullOrEmpty(path))
                return false;
            string original = OriginalPath(path);
            if (!System.IO.File.Exists(original))
                return false;

            _assetsToSave.Remove(model.transform.root.gameObject);
            System.IO.File.Copy(original, path, true);
            System.IO.File.Delete(original);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return true;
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

        /// <summary>The socket shown in <see cref="DrawList"/>. Follows the active handle.</summary>
        private string _shownKey = Points[0].Key;

        /// <summary>
        /// One socket at a time, picked from a dropdown (missing ones marked), like the Character
        /// Creator's body sockets. Picking one makes it the Scene-view handle, and clicking a dot in
        /// the Scene view shows it here. Edits go to all targets; a missing socket offers Create /
        /// Use Selection when <see cref="CanCreate"/>.
        /// </summary>
        public void DrawList(WeaponModel shown, IReadOnlyList<WeaponModel> targets)
        {
            EditorGUILayout.LabelField(GripAxesHelp, EditorStyles.wordWrappedMiniLabel);
            bool hasOptics = shown != null && shown.Optics.Count > 0;
            Point[] points = Points.Where(p => (p.Key != OpticKey || hasOptics) && (IncludeOptics || !IsOpticSocket(p.Key))).ToArray();
            if (Selected != null && points.Any(p => p.Key == Selected))
                _shownKey = Selected;
            int index = Mathf.Max(0, System.Array.FindIndex(points, p => p.Key == _shownKey));
            Point point = points[index];
            Transform t = Resolve(shown, point.Key, Optic);

            string[] names = points.Select(p => Resolve(shown, p.Key, Optic) != null ? p.Label : $"{p.Label}  (none)").ToArray();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    int picked = EditorGUILayout.Popup(new GUIContent("Socket", "Pick a socket to tune; it becomes the Scene-view handle."), index, names);
                    if (picked != index)
                    {
                        point = points[picked];
                        _shownKey = point.Key;
                        t = Resolve(shown, point.Key, Optic);
                        GUIUtility.keyboardControl = 0;
                        Select(t != null ? point.Key : null);
                    }

                    using (new EditorGUI.DisabledScope(t == null))
                    {
                        bool on = GUILayout.Toggle(Selected == point.Key && t != null, "Handle", EditorStyles.miniButtonLeft, GUILayout.Width(60f));
                        if (t != null && on != (Selected == point.Key))
                            Select(on ? point.Key : null);
                        if (GUILayout.Button("Select", EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                        {
                            Selection.activeTransform = t;
                            EditorGUIUtility.PingObject(t);
                        }
                    }
                }

                if (t == null)
                {
                    EditorGUILayout.LabelField($"This gun has no {point.Label.ToLowerInvariant()} socket.", EditorStyles.miniLabel);
                    if (!CanCreate)
                        return;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (point.Creatable && GUILayout.Button(new GUIContent("Create", "Add it at a guessed spot, then drag it into place."), EditorStyles.miniButtonLeft))
                            Create(shown, point);
                        using (new EditorGUI.DisabledScope(!IsPartOf(Selection.activeTransform, shown)))
                        {
                            if (GUILayout.Button(new GUIContent("Use Selection", "Use the object selected in this prefab."), point.Creatable ? EditorStyles.miniButtonRight : EditorStyles.miniButton))
                                Assign(shown, point.Key, Selection.activeTransform);
                        }
                    }

                    return;
                }

                EditorGUI.BeginChangeCheck();
                Vector3 position = EditorGUILayout.Vector3Field("Position", t.localPosition);
                Vector3 rotation = EditorGUILayout.Vector3Field("Rotation", t.localEulerAngles);
                if (EditorGUI.EndChangeCheck())
                {
                    WritePoint(targets, point.Key, position, Quaternion.Euler(rotation));
                    FlushSaves();
                }

                if (IsGrip(point.Key) && GUILayout.Button(new GUIContent("Square With The Gun", "Line the grip's axes up with the gun's (no rake), keeping its position. Moves the hand on every body."), EditorStyles.miniButton))
                {
                    Quaternion local = t.parent != null ? Quaternion.Inverse(t.parent.rotation) * shown.transform.rotation : shown.transform.rotation;
                    WritePoint(targets, point.Key, t.localPosition, local);
                    FlushSaves();
                }
            }
        }

        /// <summary>
        /// One socket's Handle / Select row and position / rotation fields (for views that edit a
        /// socket outside <see cref="DrawList"/>, e.g. the Weapon Creator's Optics tab).
        /// </summary>
        public void DrawPoint(WeaponModel shown, IReadOnlyList<WeaponModel> targets, string key, string label)
        {
            Transform t = Resolve(shown, key, Optic);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(t == null))
                {
                    bool on = GUILayout.Toggle(Selected == key && t != null, "Handle", EditorStyles.miniButtonLeft, GUILayout.Width(60f));
                    if (t != null && on != (Selected == key))
                        Select(on ? key : null);
                    if (GUILayout.Button("Select", EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                    {
                        Selection.activeTransform = t;
                        EditorGUIUtility.PingObject(t);
                    }
                }
            }

            if (t == null)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                return;
            }

            EditorGUI.BeginChangeCheck();
            Vector3 position = EditorGUILayout.Vector3Field("Position", t.localPosition);
            Vector3 rotation = EditorGUILayout.Vector3Field("Rotation", t.localEulerAngles);
            if (EditorGUI.EndChangeCheck())
            {
                WritePoint(targets, key, position, Quaternion.Euler(rotation));
                FlushSaves();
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

            if (point.Key == SightKey && SightFixedToEye)
            {
                float size = HandleUtility.GetHandleSize(position);
                Handles.DrawWireDisc(position, SceneView.currentDrawingSceneView != null ? SceneView.currentDrawingSceneView.camera.transform.forward : Vector3.forward, size * 0.08f);
                Handles.Label(position + Vector3.up * size * 0.2f, "Sight - held on the eye while aiming.\nDrag the gun (ADS position handle) instead.", EditorStyles.miniLabel);
                return;
            }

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

            // Aiming down sights puts the sight on the camera and points the barrel (the muzzle's
            // forward) down the view: show that line of sight.
            if (point.Key == SightKey && t.GetComponentInParent<WeaponModel>() is WeaponModel owner && owner.Muzzle != null)
            {
                Vector3 view = owner.Muzzle.forward;
                Handles.DrawDottedLine(position, position + view * 2f, 3f);
                Handles.Label(position + view * 2f, "ADS view (sight goes on the camera)", EditorStyles.miniLabel);
                Handles.color = point.Color;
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
