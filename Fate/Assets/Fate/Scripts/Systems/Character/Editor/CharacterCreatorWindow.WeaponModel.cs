using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// The Tuner's weapon "Model" section: the gun's own placement (in-hand offset, holster pose)
    /// and its points (grips, sight, muzzle...), with Scene handles on the gun on this character.
    /// Edits go to the gun's prefab - so every weapon type using that mesh - and to spawned copies
    /// so they show live.
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private static readonly Dictionary<WeaponModel, string> s_modelUsers = new();
        private static readonly Color PlacementColor = new(0.55f, 0.6f, 1f);

        private void DrawWeaponModel(WeaponArchetype archetype, WeaponCarrier carrier, WeaponSwitcher switcher)
        {
            _modelArchetype = archetype;
            _modelCarrier = carrier;
            WeaponModel asset = archetype.Model;
            if (asset == null)
                return;

            WeaponModel shown = ShownModel(archetype, carrier, switcher, out WeaponMount mount, out bool inHand);
            List<WeaponModel> targets = ModelTargets(asset);
            _modelHandles.Optic = archetype.Optic;
            _modelHandles.ShowDots = s_showAllHandles;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Model", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField(asset, typeof(WeaponModel), false);
                    if (GUILayout.Button(new GUIContent("Weapon Creator", "Edit this gun's prefab on its own (add points, optics...)."), EditorStyles.miniButton, GUILayout.Width(100f)))
                        WeaponCreatorWindow.Edit(asset);
                }

                EditorGUILayout.LabelField($"Changes the gun's prefab - used by: {ModelUsers(asset)}.", EditorStyles.miniLabel);
                if (shown == null)
                {
                    EditorGUILayout.HelpBox(Application.isPlaying
                        ? "This pawn isn't carrying this weapon - numbers only."
                        : "Turn on the weapon preview below to see and drag the gun's points.", MessageType.None);
                }

                DrawInHandOffset(archetype, targets, shown != null && inHand);
                DrawHolsterPose(archetype, targets, shown != null && !inHand ? mount : null);

                EditorGUILayout.Space(2f);
                EditorGUILayout.LabelField("Points", EditorStyles.miniBoldLabel);
                _modelHandles.DrawList(shown != null ? shown : asset, targets);
            }
        }

        // --- In hand ------------------------------------------------------------------------------

        private void DrawInHandOffset(WeaponArchetype archetype, List<WeaponModel> targets, bool canHandle)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                Vector3 value = EditorGUILayout.Vector3Field(new GUIContent("In-hand offset", "Where the gun sits relative to the character's hand point once drawn."), archetype.InHandOffset);
                if (EditorGUI.EndChangeCheck())
                    SetInHandOffset(archetype, targets, value);
                HandleToggle(InHandHandle, canHandle, "Shown while this gun is in hand.");
            }

            var so = new SerializedObject(archetype);
            SerializedProperty overrides = so.FindProperty("overrideInHandOffset");
            EditorGUI.BeginChangeCheck();
            bool own = EditorGUILayout.ToggleLeft(new GUIContent("Own offset for this weapon type", "Store the offset on this archetype instead of the gun's prefab (when it must differ from others using the same mesh)."), overrides.boolValue);
            if (!EditorGUI.EndChangeCheck())
                return;

            Vector3 current = archetype.InHandOffset;
            overrides.boolValue = own;
            if (own)
                so.FindProperty("inHandOffset").vector3Value = current;
            so.ApplyModifiedProperties();
            RefreshInHandOffsets();
        }

        private void SetInHandOffset(WeaponArchetype archetype, List<WeaponModel> targets, Vector3 value)
        {
            if (archetype.OverridesInHandOffset)
            {
                var so = new SerializedObject(archetype);
                so.FindProperty("inHandOffset").vector3Value = value;
                so.ApplyModifiedProperties();
            }
            else
            {
                _modelHandles.EditFields(targets, so => so.FindProperty("inHandOffset").vector3Value = value);
                if (GUIUtility.hotControl == 0)
                    _modelHandles.FlushSaves();
            }

            RefreshInHandOffsets();
        }

        private static void RefreshInHandOffsets()
        {
            if (!Application.isPlaying)
                return;
            foreach (WeaponSwitcher switcher in FindObjectsByType<WeaponSwitcher>(FindObjectsSortMode.None))
                switcher.RefreshInHandOffset();
        }

        // --- Holster ------------------------------------------------------------------------------

        private void DrawHolsterPose(WeaponArchetype archetype, List<WeaponModel> targets, WeaponMount shownOn)
        {
            WeaponMount mount = shownOn;
            if (mount == null && archetype.Class != null && archetype.Class.PreferredMounts is { Length: > 0 } preferred)
                mount = preferred[0];

            var so = new SerializedObject(archetype.Model);
            int index = HolsterOverrideIndex(so, mount);
            SerializedProperty element = index >= 0 ? so.FindProperty("holsterOverrides").GetArrayElementAtIndex(index) : null;
            Vector3 position = element != null ? element.FindPropertyRelative("position").vector3Value : so.FindProperty("holsterPosition").vector3Value;
            Vector3 rotation = element != null ? element.FindPropertyRelative("rotation").vector3Value : so.FindProperty("holsterRotation").vector3Value;

            string where = mount != null ? mount.name : "no mount";
            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope())
            {
                position = EditorGUILayout.Vector3Field(new GUIContent($"Holster ({where})", "Offset from the mount point while holstered."), position);
                HandleToggle(HolsterHandle, shownOn != null, "Shown while this gun is holstered (put another one in hand).");
            }

            rotation = EditorGUILayout.Vector3Field("Holster rotation", rotation);
            if (EditorGUI.EndChangeCheck())
            {
                SetHolsterPose(targets, mount, position, rotation);
                _modelHandles.FlushSaves();
            }

            if (mount == null)
                return;

            EditorGUI.BeginChangeCheck();
            bool own = EditorGUILayout.ToggleLeft(new GUIContent($"Own pose on {mount.name}", "Hang differently on this mount than on the gun's other mounts."), index >= 0);
            if (!EditorGUI.EndChangeCheck())
                return;

            _modelHandles.EditFields(targets, model =>
            {
                SerializedProperty list = model.FindProperty("holsterOverrides");
                int i = HolsterOverrideIndex(model, mount);
                if (own && i < 0)
                {
                    list.arraySize++;
                    SerializedProperty added = list.GetArrayElementAtIndex(list.arraySize - 1);
                    added.FindPropertyRelative("mount").objectReferenceValue = mount;
                    added.FindPropertyRelative("position").vector3Value = model.FindProperty("holsterPosition").vector3Value;
                    added.FindPropertyRelative("rotation").vector3Value = model.FindProperty("holsterRotation").vector3Value;
                }
                else if (!own && i >= 0)
                {
                    list.DeleteArrayElementAtIndex(i);
                }
            });
            _modelHandles.FlushSaves();
        }

        private static int HolsterOverrideIndex(SerializedObject model, WeaponMount mount)
        {
            SerializedProperty list = model.FindProperty("holsterOverrides");
            if (mount == null || list == null)
                return -1;

            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).FindPropertyRelative("mount").objectReferenceValue == mount)
                    return i;
            }

            return -1;
        }

        /// <summary>Sets the holster pose used on <paramref name="mount"/> (its own pose if it has one, else the default).</summary>
        private void SetHolsterPose(List<WeaponModel> targets, WeaponMount mount, Vector3 position, Vector3 rotation)
        {
            _modelHandles.EditFields(targets, model =>
            {
                int i = HolsterOverrideIndex(model, mount);
                if (i >= 0)
                {
                    SerializedProperty element = model.FindProperty("holsterOverrides").GetArrayElementAtIndex(i);
                    element.FindPropertyRelative("position").vector3Value = position;
                    element.FindPropertyRelative("rotation").vector3Value = rotation;
                }
                else
                {
                    model.FindProperty("holsterPosition").vector3Value = position;
                    model.FindProperty("holsterRotation").vector3Value = rotation;
                }
            });
        }

        // --- Shown gun and targets ----------------------------------------------------------------

        /// <summary>The copy of this weapon on the tuned character: the live one in Play mode, the preview gun otherwise.</summary>
        private WeaponModel ShownModel(WeaponArchetype archetype, WeaponCarrier carrier, WeaponSwitcher switcher, out WeaponMount mount, out bool inHand)
        {
            mount = null;
            inHand = false;

            if (Application.isPlaying)
            {
                CarriedWeapon carried = carrier.Carried.FirstOrDefault(c => c.Archetype == archetype);
                if (carried == null)
                    return null;
                mount = carried.Mount;
                inHand = switcher != null && switcher.Current == carried;
                return carried.Model;
            }

            int index = System.Array.IndexOf(_preview.Weapons, archetype);
            WeaponModel model = _preview.ModelAt(index);
            if (model == null)
                return null;
            inHand = index == _preview.InHand;
            mount = _preview.MountAt(index);
            return model;
        }

        /// <summary>Everything an edit to <paramref name="asset"/> goes to: the prefab and every spawned copy of it.</summary>
        private List<WeaponModel> ModelTargets(WeaponModel asset)
        {
            var targets = new List<WeaponModel> { asset };
            if (Application.isPlaying)
            {
                foreach (WeaponCarrier carrier in FindObjectsByType<WeaponCarrier>(FindObjectsSortMode.None))
                {
                    foreach (CarriedWeapon carried in carrier.Carried)
                    {
                        if (carried.Model != null && carried.Archetype != null && carried.Archetype.Model == asset)
                            targets.Add(carried.Model);
                    }
                }
            }
            else
            {
                targets.AddRange(_preview.ModelsOf(asset));
            }

            return targets;
        }

        private static string ModelUsers(WeaponModel asset)
        {
            if (s_modelUsers.TryGetValue(asset, out string users))
                return users;

            users = string.Join(", ", AssetDatabase.FindAssets("t:WeaponArchetype")
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeaponArchetype>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(a => a != null && a.Model == asset)
                .Select(a => a.DisplayName));
            s_modelUsers[asset] = users;
            return users;
        }

        private static CharacterWeaponMounts MountsOf(WeaponCarrier carrier) =>
            new SerializedObject(carrier).FindProperty("mounts").objectReferenceValue as CharacterWeaponMounts;

        private void HandleToggle(int id, bool enabled, string tooltip)
        {
            using (new EditorGUI.DisabledScope(!enabled))
            {
                bool on = GUILayout.Toggle(_handle == id && enabled, new GUIContent("Handle", tooltip), EditorStyles.miniButton, GUILayout.Width(60f));
                if (enabled && on != (_handle == id))
                {
                    _handle = on ? id : NoHandle;
                    SceneView.RepaintAll();
                }
            }
        }

        // --- Scene --------------------------------------------------------------------------------

        private void WeaponModelScene()
        {
            if (_modelArchetype == null || _modelCarrier == null || _modelArchetype.Model == null)
                return;

            _modelCarrier.TryGetComponent(out WeaponSwitcher switcher);
            WeaponModel shown = ShownModel(_modelArchetype, _modelCarrier, switcher, out WeaponMount mount, out bool inHand);
            if (shown == null || !shown.gameObject.activeInHierarchy)
                return;

            List<WeaponModel> targets = ModelTargets(_modelArchetype.Model);
            _modelHandles.SceneGUI(shown, targets);

            CharacterWeaponMounts mounts = MountsOf(_modelCarrier);
            if (mounts == null)
                return;

            Color previous = Handles.color;
            Handles.color = PlacementColor;
            if (inHand)
                InHandScene(shown, targets, mounts);
            else if (mount != null && mounts.GetPoint(mount) is Transform point && point != null)
                HolsterScene(shown, targets, mount, point);
            Handles.color = previous;
        }

        private void InHandScene(WeaponModel shown, List<WeaponModel> targets, CharacterWeaponMounts mounts)
        {
            Vector3 position = shown.transform.position;
            if (_handle != InHandHandle)
            {
                if (s_showAllHandles)
                    PickDot(position, "In hand", InHandHandle);
                return;
            }

            EditorGUI.BeginChangeCheck();
            Vector3 moved = Handles.PositionHandle(position, shown.transform.rotation);
            Handles.Label(moved + Vector3.up * HandleUtility.GetHandleSize(moved) * 0.2f, "In-hand offset");
            if (!EditorGUI.EndChangeCheck())
                return;

            // The offset lives in the offset point's parent space (the switcher moves the offset point by it).
            Transform offsetPoint = mounts.InHandOffsetPoint;
            Transform space = offsetPoint != null && offsetPoint.parent != null ? offsetPoint.parent : shown.transform;
            Vector3 delta = space.InverseTransformVector(moved - position);
            SetInHandOffset(_modelArchetype, targets, _modelArchetype.InHandOffset + delta);
        }

        private void HolsterScene(WeaponModel shown, List<WeaponModel> targets, WeaponMount mount, Transform point)
        {
            Vector3 position = shown.transform.position;
            Quaternion rotation = shown.transform.rotation;
            if (_handle != HolsterHandle)
            {
                if (s_showAllHandles)
                    PickDot(position, "Holster", HolsterHandle);
                return;
            }

            EditorGUI.BeginChangeCheck();
            if (Tools.current == Tool.Rotate)
                rotation = Handles.RotationHandle(rotation, position);
            else
                position = Handles.PositionHandle(position, Tools.pivotRotation == PivotRotation.Local ? rotation : Quaternion.identity);
            Handles.Label(position + Vector3.up * HandleUtility.GetHandleSize(position) * 0.2f, $"Holster ({mount.name})");
            if (!EditorGUI.EndChangeCheck())
                return;

            Quaternion inverse = Quaternion.Inverse(point.rotation);
            SetHolsterPose(targets, mount, inverse * (position - point.position), (inverse * rotation).eulerAngles);
        }
    }
}
