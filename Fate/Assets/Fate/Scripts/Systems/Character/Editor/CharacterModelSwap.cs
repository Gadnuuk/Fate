using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fate.Systems.Character;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Replaces a pawn's character model (mesh + skeleton + Animator) with another Humanoid
    /// character, e.g. a Synty one. Everything Fate hung on the old skeleton is moved to the
    /// matching Humanoid bone of the new one: weapon mounts, camera anchors, the hand slot, the rig
    /// objects and the hit boxes. Animations keep working through Humanoid retargeting.
    ///
    /// Placement: both skeletons are put in their avatar's T-pose (the pose Humanoid retargeting is
    /// relative to); each helper keeps its world rotation and its offset from its bone, scaled by
    /// the characters' height ratio. That's what makes the new placement follow the same
    /// animation the same way, even though the two rigs' bones point in different directions.
    /// Proportions still differ, so mounts, hand slot and camera height want a look afterwards.
    /// </summary>
    internal static class CharacterModelSwap
    {
        public static bool Swap(GameObject pawnRoot, GameObject modelPrefab, StringBuilder log)
        {
            Animator oldAnimator = FindHumanoidAnimator(pawnRoot);
            if (oldAnimator == null)
            {
                log.AppendLine("  ! template has no Humanoid Animator to replace");
                return false;
            }

            Transform oldModel = oldAnimator.transform;
            var newModelGo = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, oldModel.parent);
            PrefabUtility.UnpackPrefabInstance(newModelGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            Transform newModel = newModelGo.transform;
            newModel.SetLocalPositionAndRotation(oldModel.localPosition, oldModel.localRotation);
            newModel.localScale = oldModel.localScale;
            newModel.SetSiblingIndex(oldModel.GetSiblingIndex());

            Animator newAnimator = FindHumanoidAnimator(newModelGo);
            if (newAnimator == null)
            {
                log.AppendLine($"  ! {modelPrefab.name} has no Humanoid Animator with an avatar");
                Object.DestroyImmediate(newModelGo);
                return false;
            }

            CopyAnimatorSettings(oldAnimator, newAnimator);

            var oldRig = new Rig(oldAnimator);
            var newRig = new Rig(newAnimator);
            Dictionary<Transform, (Vector3, Quaternion, Vector3)> newRestPose = newRig.CapturePose();
            oldRig.ApplyTPose();
            newRig.ApplyTPose();

            float scale = HeightRatio(oldRig, newRig, oldModel, newModel);
            log.AppendLine($"  character height ratio {scale:0.###}");

            // Transform map for retargeting references: old bones -> matching new bones.
            var map = new Dictionary<Object, Object>
            {
                [oldAnimator] = newAnimator,
                [oldModel] = newModel,
                [oldModel.gameObject] = newModelGo,
            };
            foreach (Transform oldBone in oldRig.Skeleton)
            {
                Transform newBone = newRig.Matching(oldRig, oldBone) ?? newModel;
                map[oldBone] = newBone;
                map[oldBone.gameObject] = newBone.gameObject;
            }

            // Rig objects and other non-skeleton children of the model root keep their local pose.
            foreach (Transform child in oldModel.Cast<Transform>().ToArray())
            {
                if (!oldRig.IsSkeleton(child))
                {
                    child.SetParent(newModel, false);
                    log.AppendLine($"  moved {child.name} to {newModel.name}");
                }
            }

            // Helpers hanging off bones: same world rotation, offset from the bone scaled.
            foreach (Transform oldBone in oldRig.Skeleton)
            {
                foreach (Transform helper in oldBone.Cast<Transform>().ToArray())
                {
                    if (oldRig.IsSkeleton(helper))
                        continue;

                    var newBone = (Transform)map[oldBone];
                    Vector3 position = newBone.position + (helper.position - oldBone.position) * scale;
                    helper.SetParent(newBone, true);
                    helper.position = position;
                    log.AppendLine($"  {helper.name}: {oldBone.name} -> {newBone.name}");
                }
            }

            TransferHitBoxes(oldRig, newRig, map, scale, log);
            CopyLayers(oldRig, newRig, oldModel, newModel);

            // Back to the new model's own rest pose; everything moved above follows its bone.
            foreach (KeyValuePair<Transform, (Vector3 p, Quaternion r, Vector3 s)> bone in newRestPose)
            {
                bone.Key.SetLocalPositionAndRotation(bone.Value.p, bone.Value.r);
                bone.Key.localScale = bone.Value.s;
            }

            int retargeted = RetargetReferences(pawnRoot, oldModel, map, log);
            log.AppendLine($"  {retargeted} references moved to the new model");

            ScaleCollider(pawnRoot, scale, log);
            AddFirstPersonHead(pawnRoot, newAnimator, log);

            // The template's body profile describes the old body - applying it would undo the re-homing above.
            if (pawnRoot.TryGetComponent(out CharacterBodyProfileApplier applier))
            {
                var applierSo = new SerializedObject(applier);
                applierSo.FindProperty("profile").objectReferenceValue = null;
                applierSo.FindProperty("animator").objectReferenceValue = newAnimator;
                applierSo.ApplyModifiedPropertiesWithoutUndo();
                log.AppendLine("  ! body profile cleared (it was for the old body) - create one for this pawn in Fate → Tools → Character Creator (Edit tab)");
            }

            string oldName = oldModel.name;
            Object.DestroyImmediate(oldModel.gameObject);
            newModelGo.name = modelPrefab.name;
            log.AppendLine($"  replaced {oldName} with {modelPrefab.name}");
            return true;
        }

        public static Animator FindHumanoidAnimator(GameObject root) =>
            root.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.avatar != null && a.avatar.isHuman);

        private static void CopyAnimatorSettings(Animator from, Animator to)
        {
            to.runtimeAnimatorController = from.runtimeAnimatorController;
            to.applyRootMotion = from.applyRootMotion;
            to.updateMode = from.updateMode;
            to.cullingMode = from.cullingMode;
        }

        private static float HeightRatio(Rig oldRig, Rig newRig, Transform oldModel, Transform newModel)
        {
            Transform oldHead = oldRig.Bone(HumanBodyBones.Head), newHead = newRig.Bone(HumanBodyBones.Head);
            if (oldHead == null || newHead == null)
                return 1f;
            float oldHeight = oldModel.InverseTransformPoint(oldHead.position).y * oldModel.lossyScale.y;
            float newHeight = newModel.InverseTransformPoint(newHead.position).y * newModel.lossyScale.y;
            return oldHeight > 0.01f && newHeight > 0.01f ? newHeight / oldHeight : 1f;
        }

        // --- Hit boxes ------------------------------------------------------------------------------

        private static void TransferHitBoxes(Rig oldRig, Rig newRig, Dictionary<Object, Object> map, float scale, StringBuilder log)
        {
            foreach (Transform oldBone in oldRig.Skeleton)
            {
                Collider[] colliders = oldBone.GetComponents<Collider>().Where(c => c is not CharacterController).ToArray();
                if (colliders.Length == 0)
                    continue;

                if (!oldRig.IsHumanBone(oldBone))
                {
                    log.AppendLine($"  ! hit box on {oldBone.name} skipped - not a Humanoid bone");
                    continue;
                }

                var newBone = (Transform)map[oldBone];
                newBone.gameObject.tag = oldBone.gameObject.tag;
                newBone.gameObject.layer = oldBone.gameObject.layer;

                if (oldBone.TryGetComponent(out Rigidbody oldBody) && !newBone.TryGetComponent(out Rigidbody _))
                    CopyComponent(oldBody, newBone.gameObject.AddComponent<Rigidbody>());

                foreach (Collider old in colliders)
                {
                    var copy = (Collider)newBone.gameObject.AddComponent(old.GetType());
                    CopyComponent(old, copy);
                    FitCollider(old, oldBone, copy, newBone, scale);
                    map[old] = copy;
                }

                log.AppendLine($"  hit box {oldBone.name} -> {newBone.name}");
            }
        }

        /// <summary>Re-expresses a collider's world shape (scaled) in the new bone's space, whose axes differ.</summary>
        private static void FitCollider(Collider old, Transform oldBone, Collider copy, Transform newBone, float scale)
        {
            Vector3 oldScale = oldBone.lossyScale, newScale = newBone.lossyScale;

            Vector3 Center(Vector3 localCenter)
            {
                Vector3 world = oldBone.TransformPoint(localCenter);
                return newBone.InverseTransformPoint(newBone.position + (world - oldBone.position) * scale);
            }

            // Which old local axis lines up with each new local axis.
            int Match(int newAxis)
            {
                Vector3 direction = Axis(newBone, newAxis);
                int best = 0;
                for (int i = 1; i < 3; i++)
                {
                    if (Mathf.Abs(Vector3.Dot(direction, Axis(oldBone, i))) > Mathf.Abs(Vector3.Dot(direction, Axis(oldBone, best))))
                        best = i;
                }

                return best;
            }

            switch (old)
            {
                case SphereCollider oldSphere when copy is SphereCollider sphere:
                    sphere.center = Center(oldSphere.center);
                    sphere.radius = oldSphere.radius * Max(oldScale) * scale / Max(newScale);
                    break;

                case CapsuleCollider oldCapsule when copy is CapsuleCollider capsule:
                {
                    Vector3 worldAxis = Axis(oldBone, oldCapsule.direction);
                    int direction = 0;
                    for (int i = 1; i < 3; i++)
                    {
                        if (Mathf.Abs(Vector3.Dot(worldAxis, Axis(newBone, i))) > Mathf.Abs(Vector3.Dot(worldAxis, Axis(newBone, direction))))
                            direction = i;
                    }

                    capsule.center = Center(oldCapsule.center);
                    capsule.direction = direction;
                    capsule.height = oldCapsule.height * oldScale[oldCapsule.direction] * scale / newScale[direction];
                    capsule.radius = oldCapsule.radius * Max(oldScale) * scale / Max(newScale);
                    break;
                }

                case BoxCollider oldBox when copy is BoxCollider box:
                {
                    Vector3 size = Vector3.zero;
                    for (int i = 0; i < 3; i++)
                    {
                        int j = Match(i);
                        size[i] = oldBox.size[j] * oldScale[j] * scale / newScale[i];
                    }

                    box.center = Center(oldBox.center);
                    box.size = size;
                    break;
                }
            }
        }

        private static void CopyComponent(Component from, Component to)
        {
            UnityEditorInternal.ComponentUtility.CopyComponent(from);
            UnityEditorInternal.ComponentUtility.PasteComponentValues(to);
        }

        private static Vector3 Axis(Transform t, int axis) => axis switch { 0 => t.right, 1 => t.up, _ => t.forward };
        private static float Max(Vector3 v) => Mathf.Max(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static void CopyLayers(Rig oldRig, Rig newRig, Transform oldModel, Transform newModel)
        {
            int modelLayer = oldModel.gameObject.layer;
            Transform oldHips = oldRig.Bone(HumanBodyBones.Hips);
            int boneLayer = oldHips != null ? oldHips.gameObject.layer : modelLayer;

            foreach (Transform t in newModel.GetComponentsInChildren<Transform>(true))
            {
                // Bones that got a hit box already have their layer; helpers moved in keep theirs.
                if (t.GetComponent<Collider>() != null || !newRig.IsSkeleton(t) && t != newModel)
                    continue;
                t.gameObject.layer = newRig.IsBone(t) ? boneLayer : modelLayer;
            }
        }

        // --- References -----------------------------------------------------------------------------

        private static int RetargetReferences(GameObject pawnRoot, Transform oldModel, Dictionary<Object, Object> map, StringBuilder log)
        {
            int count = 0;
            foreach (Component component in pawnRoot.GetComponentsInChildren<Component>(true))
            {
                // Transforms are skipped: their parent/children links must not be remapped.
                if (component == null || component is Transform || component.transform.IsChildOf(oldModel))
                    continue;

                var so = new SerializedObject(component);
                SerializedProperty property = so.GetIterator();
                bool changed = false;
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue == null)
                        continue;

                    Object value = property.objectReferenceValue;
                    if (map.TryGetValue(value, out Object replacement))
                    {
                        property.objectReferenceValue = replacement;
                        changed = true;
                        count++;
                    }
                    else if (value is Component c && c != null && c.transform.IsChildOf(oldModel) || value is GameObject g && g != null && g.transform.IsChildOf(oldModel))
                    {
                        log.AppendLine($"  ! {component.GetType().Name}.{property.propertyPath} pointed at {value.name} on the old model - cleared");
                        property.objectReferenceValue = null;
                        changed = true;
                    }
                }

                if (changed)
                    so.ApplyModifiedPropertiesWithoutUndo();
            }

            return count;
        }

        private static void ScaleCollider(GameObject pawnRoot, float scale, StringBuilder log)
        {
            if (Mathf.Approximately(scale, 1f) || !pawnRoot.TryGetComponent(out CharacterController controller))
                return;

            controller.height *= scale;
            controller.radius *= scale;
            controller.center *= scale;

            if (pawnRoot.TryGetComponent(out CharacterMotor motor))
            {
                var so = new SerializedObject(motor);
                SerializedProperty crouch = so.FindProperty("crouchColliderHeight");
                if (crouch != null)
                    crouch.floatValue *= scale;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            log.AppendLine($"  CharacterController scaled to height {controller.height:0.##}");
        }

        private static void AddFirstPersonHead(GameObject pawnRoot, Animator animator, StringBuilder log)
        {
            var runner = pawnRoot.GetComponentInChildren<CharacterRigRunner>(true);
            var views = pawnRoot.GetComponentInChildren<CharacterViewModes>(true);
            if (runner == null)
                return;

            if (!runner.TryGetComponent(out CharacterFirstPersonHead head))
                head = runner.gameObject.AddComponent<CharacterFirstPersonHead>();
            var so = new SerializedObject(head);
            so.FindProperty("animator").objectReferenceValue = animator;
            if (views != null)
                so.FindProperty("firstPersonCamera").objectReferenceValue = new SerializedObject(views).FindProperty("firstPersonCamera").objectReferenceValue;
            so.ApplyModifiedPropertiesWithoutUndo();

            var runnerSo = new SerializedObject(runner);
            runnerSo.FindProperty("firstPersonHead").objectReferenceValue = head;
            runnerSo.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("  + CharacterFirstPersonHead (hides the head from the first-person camera)");
        }

        // --- Skeleton helper ------------------------------------------------------------------------

        /// <summary>A model's skeleton as its Humanoid avatar describes it.</summary>
        private sealed class Rig
        {
            private readonly Transform _root;
            private readonly HumanDescription _description;
            private readonly Dictionary<string, Transform> _byName = new();
            private readonly Dictionary<HumanBodyBones, Transform> _human = new();
            private readonly Dictionary<Transform, HumanBodyBones> _humanOf = new();
            private readonly HashSet<Transform> _skeleton = new();

            public Rig(Animator animator)
            {
                _root = animator.transform;
                _description = animator.avatar.humanDescription;

                foreach (Transform t in _root.GetComponentsInChildren<Transform>(true))
                    _byName.TryAdd(t.name, t);

                foreach (SkeletonBone bone in _description.skeleton)
                {
                    if (_byName.TryGetValue(bone.name, out Transform t) && t != _root)
                        _skeleton.Add(t);
                }

                string[] names = HumanTrait.BoneName;
                foreach (HumanBone human in _description.human)
                {
                    int index = System.Array.IndexOf(names, human.humanName);
                    if (index >= 0 && index < (int)HumanBodyBones.LastBone && _byName.TryGetValue(human.boneName, out Transform t))
                    {
                        _human[(HumanBodyBones)index] = t;
                        _humanOf[t] = (HumanBodyBones)index;
                    }
                }
            }

            /// <summary>Transforms from the model file (bones, and mesh objects) - not things added to it later.</summary>
            public IEnumerable<Transform> Skeleton => _skeleton.ToArray();

            public bool IsSkeleton(Transform t) => _skeleton.Contains(t);
            public bool IsBone(Transform t) => _skeleton.Contains(t) && t.GetComponent<Renderer>() == null;
            public bool IsHumanBone(Transform t) => _humanOf.ContainsKey(t);
            public Transform Bone(HumanBodyBones bone) => _human.TryGetValue(bone, out Transform t) ? t : null;

            /// <summary>The bone in this rig matching <paramref name="otherBone"/> of another rig: same Humanoid bone, else its nearest Humanoid ancestor's.</summary>
            public Transform Matching(Rig other, Transform otherBone)
            {
                for (Transform t = otherBone; t != null && t != other._root; t = t.parent)
                {
                    if (other._humanOf.TryGetValue(t, out HumanBodyBones human))
                    {
                        // Unmapped in this rig (e.g. an optional finger or UpperChest): walk up the Humanoid hierarchy.
                        for (int b = (int)human; b >= 0; b = HumanTrait.GetParentBone(b))
                        {
                            Transform mine = Bone((HumanBodyBones)b);
                            if (mine != null)
                                return mine;
                        }
                    }
                }

                return null;
            }

            public Dictionary<Transform, (Vector3, Quaternion, Vector3)> CapturePose() =>
                _skeleton.ToDictionary(t => t, t => (t.localPosition, t.localRotation, t.localScale));

            /// <summary>Puts the skeleton in the pose the avatar was configured in (its T-pose).</summary>
            public void ApplyTPose()
            {
                foreach (SkeletonBone bone in _description.skeleton)
                {
                    if (_byName.TryGetValue(bone.name, out Transform t) && t != _root)
                    {
                        t.SetLocalPositionAndRotation(bone.position, bone.rotation);
                        t.localScale = bone.scale;
                    }
                }
            }
        }
    }
}
