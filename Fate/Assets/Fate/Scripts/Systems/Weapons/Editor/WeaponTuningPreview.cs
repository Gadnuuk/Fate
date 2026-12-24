using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fate.EditorTools
{
    /// <summary>
    /// Edit-mode weapon preview for tuning (used by the Character Creator outside Play mode): poses
    /// the character in an animation frame, shows one starting weapon in the hand (hands IK'd onto
    /// its grips) and the rest on their mounts, refreshed live as helpers move.
    ///
    /// Nothing from it is saved: the pose is sampled through AnimationMode (reverted on stop) and the
    /// preview guns are DontSave objects outside the prefab. Saving the prefab while it runs (by
    /// hand or Auto Save) is safe too: just before the save the pose is reverted and the arm bones
    /// the hand IK bent are put back, and the pose comes back on the next editor update.
    /// </summary>
    internal sealed class WeaponTuningPreview
    {
        private readonly List<WeaponModel> _models = new();
        private readonly List<WeaponMount> _modelMounts = new();
        private WeaponCarrier _carrier;
        private CharacterWeaponMounts _mounts;
        private Animator _animator;
        private CharacterHandIK _rightHand, _leftHand;

        private static readonly HumanBodyBones[] ArmBones =
        {
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        };

        // The arm bones' own poses, put back after the IK bent them (in case AnimationMode didn't record one).
        private readonly List<(Transform bone, Vector3 position, Quaternion rotation)> _armPoses = new();
        private bool _resumePose;

        public WeaponArchetype[] Weapons { get; private set; } = new WeaponArchetype[0];
        public AnimationClip[] Clips { get; private set; } = new AnimationClip[0];
        /// <summary>Index of the weapon in hand; -1 = nothing in hand (every gun on its mount).</summary>
        public int InHand { get; set; }
        public string ClipName { get; set; }
        public float ClipTime { get; set; }
        public bool Running { get; private set; }

        /// <summary>Show the gun in hand aimed down its sight: the sight on the eye, the barrel down the view (as <see cref="WeaponAimAlignment"/> does in game).</summary>
        public bool Aiming { get; set; }

        /// <summary>Where the sight goes when aiming (the pawn's <see cref="WeaponAimAlignment"/> eye point), or null.</summary>
        public Transform EyePoint { get; private set; }

        private CharacterCameraAnchor _cameraAnchor;

        /// <summary>
        /// Where the eye is on the posed character. In game <see cref="CharacterCameraAnchor"/> moves
        /// the camera rig onto a head socket every frame; in a prefab nothing does, so the rig sits
        /// at its rest spot (by the feet). This puts it on the head socket the same way (no smoothing).
        /// </summary>
        public bool TryGetEye(out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = default;
            if (EyePoint == null)
                return false;

            position = EyePoint.position;
            rotation = EyePoint.rotation;
            if (_cameraAnchor != null)
            {
                foreach (CharacterCameraAnchor.Anchor a in _cameraAnchor.Anchors)
                {
                    if (a.source == null || a.anchor == null || !EyePoint.IsChildOf(a.anchor))
                        continue;
                    position = a.source.position + (EyePoint.position - a.anchor.position);
                    break;
                }
            }

            return true;
        }
        public WeaponCarrier Carrier => _carrier;
        public CharacterWeaponMounts Mounts => _mounts;

        /// <summary>The preview gun for weapon <paramref name="index"/> (null if not running).</summary>
        public WeaponModel ModelAt(int index) => Running && index >= 0 && index < _models.Count ? _models[index] : null;

        /// <summary>The mount the preview gun <paramref name="index"/> hangs on (null when in hand).</summary>
        public WeaponMount MountAt(int index) => Running && index != InHand && index >= 0 && index < _modelMounts.Count ? _modelMounts[index] : null;

        /// <summary>Preview guns spawned from <paramref name="modelAsset"/>.</summary>
        public IEnumerable<WeaponModel> ModelsOf(WeaponModel modelAsset)
        {
            for (int i = 0; i < _models.Count; i++)
            {
                if (_models[i] != null && Weapons[i] != null && Weapons[i].Model == modelAsset)
                    yield return _models[i];
            }
        }

        /// <summary>A grip on the gun shown in hand, while the preview runs.</summary>
        public Transform HeldGrip(WeaponGrip grip)
        {
            WeaponModel held = Running && InHand >= 0 && InHand < _models.Count ? _models[InHand] : null;
            return held != null ? held.GetGrip(grip) : null;
        }

        /// <summary>Reads the carrier's setup without starting (to fill the UI).</summary>
        public bool Bind(WeaponCarrier carrier)
        {
            if (carrier == _carrier && carrier != null)
                return true;

            Stop();
            _carrier = carrier;
            if (carrier == null)
                return false;

            var so = new SerializedObject(carrier);
            _mounts = so.FindProperty("mounts").objectReferenceValue as CharacterWeaponMounts;
            SerializedProperty weapons = so.FindProperty("startingWeapons");
            Weapons = new WeaponArchetype[weapons.arraySize];
            for (int i = 0; i < Weapons.Length; i++)
                Weapons[i] = weapons.GetArrayElementAtIndex(i).objectReferenceValue as WeaponArchetype;

            if (carrier.TryGetComponent(out WeaponSwitcher switcher))
            {
                var switcherSo = new SerializedObject(switcher);
                _animator = switcherSo.FindProperty("animator").objectReferenceValue as Animator;
                _rightHand = switcherSo.FindProperty("rightHandIK").objectReferenceValue as CharacterHandIK;
                _leftHand = switcherSo.FindProperty("leftHandIK").objectReferenceValue as CharacterHandIK;
            }

            var alignment = carrier.transform.root.GetComponentInChildren<WeaponAimAlignment>(true);
            EyePoint = alignment != null ? new SerializedObject(alignment).FindProperty("eyePoint").objectReferenceValue as Transform : null;
            _cameraAnchor = carrier.transform.root.GetComponentInChildren<CharacterCameraAnchor>(true);

            Clips = _animator != null && _animator.runtimeAnimatorController != null
                ? _animator.runtimeAnimatorController.animationClips.Where(c => c != null).Distinct().OrderBy(c => c.name).ToArray()
                : new AnimationClip[0];

            if (Clips.All(c => c.name != ClipName) && Clips.Length > 0)
            {
                ClipName = (Clips.FirstOrDefault(c => c.name.Contains("Aim_C_Idle"))
                            ?? Clips.FirstOrDefault(c => c.name.Contains("Idle"))
                            ?? Clips[0]).name;
            }

            InHand = Mathf.Clamp(InHand, -1, Weapons.Length - 1);
            return _mounts != null && Weapons.Length > 0;
        }

        /// <summary>Reads <paramref name="carrier"/>'s setup again (e.g. its starting weapons changed). Stops the preview; start it again after.</summary>
        public bool Rebind(WeaponCarrier carrier)
        {
            Stop();
            _carrier = null;
            return Bind(carrier);
        }

        public void Start()
        {
            if (Running || Application.isPlaying || _carrier == null || _mounts == null)
                return;

            Scene scene = _carrier.gameObject.scene;
            foreach (WeaponArchetype archetype in Weapons)
            {
                WeaponModel model = null;
                if (archetype != null && archetype.Model != null)
                {
                    model = Object.Instantiate(archetype.Model);
                    model.UseOptic(archetype.Optic);
                    model.ApplyFinish(archetype.Finish);
                    model.name = $"[Preview] {archetype.DisplayName}";
                    model.gameObject.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
                    if (scene.IsValid())
                        SceneManager.MoveGameObjectToScene(model.gameObject, scene);
                }

                _models.Add(model);
                _modelMounts.Add(null);
            }

            CaptureArms();
            if (_animator != null && !AnimationMode.InAnimationMode())
                AnimationMode.StartAnimationMode();

            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += HandlePlayMode;
            PrefabStage.prefabSaving += HandlePrefabSaving;
            Running = true;
            Tick();
        }

        public void Stop()
        {
            if (!Running)
                return;

            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= HandlePlayMode;
            PrefabStage.prefabSaving -= HandlePrefabSaving;

            foreach (WeaponModel model in _models)
            {
                if (model != null)
                    Object.DestroyImmediate(model.gameObject);
            }

            _models.Clear();
            _modelMounts.Clear();
            RevertPose();
            _armPoses.Clear();
            _resumePose = false;
            Running = false;
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Just before the pawn's prefab is saved: drop the sampled pose and put the IK-bent arms
        /// back, so the save writes the prefab's real values. The pose resumes on the next update
        /// (the save itself is synchronous).
        /// </summary>
        private void HandlePrefabSaving(GameObject root)
        {
            if (!Running || _carrier == null || root == null || !_carrier.transform.IsChildOf(root.transform))
                return;

            RevertPose();
            _resumePose = true;
        }

        private void RevertPose()
        {
            if (AnimationMode.InAnimationMode())
                AnimationMode.StopAnimationMode();
            foreach ((Transform bone, Vector3 position, Quaternion rotation) in _armPoses)
            {
                if (bone != null)
                    bone.SetLocalPositionAndRotation(position, rotation);
            }
        }

        private void CaptureArms()
        {
            _armPoses.Clear();
            if (_animator == null || !_animator.isHuman)
                return;

            foreach (HumanBodyBones id in ArmBones)
            {
                Transform bone = _animator.GetBoneTransform(id);
                if (bone != null)
                    _armPoses.Add((bone, bone.localPosition, bone.localRotation));
            }
        }

        private void HandlePlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
                Stop();
        }

        private void Tick()
        {
            if (_carrier == null || _mounts == null || Application.isPlaying)
            {
                Stop();
                return;
            }

            if (_resumePose)
            {
                _resumePose = false;
                if (_animator != null && !AnimationMode.InAnimationMode())
                    AnimationMode.StartAnimationMode();
            }

            AnimationClip clip = Clips.FirstOrDefault(c => c.name == ClipName);
            bool posed = _animator != null && clip != null && AnimationMode.InAnimationMode();
            if (posed)
            {
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(_animator.gameObject, clip, ClipTime * clip.length);
                AnimationMode.EndSampling();
            }

            var usedMounts = new HashSet<WeaponMount>();
            for (int i = 0; i < _models.Count; i++)
            {
                WeaponModel model = _models[i];
                if (model == null)
                    continue;

                if (i == InHand)
                {
                    PlaceInHand(model, Weapons[i]);
                    continue;
                }

                WeaponMount mount = FreeMount(Weapons[i], usedMounts);
                _modelMounts[i] = mount;
                Transform point = mount != null ? _mounts.GetPoint(mount) : null;
                model.gameObject.SetActive(point != null);
                if (point != null)
                {
                    model.HolsteredPose(mount, point, out Vector3 position, out Quaternion rotation);
                    model.transform.SetPositionAndRotation(position, rotation);
                }
            }

            // Only while posed: AnimationMode reverts the bones the IK bends; without it they'd stay bent in the prefab.
            WeaponModel held = InHand >= 0 && InHand < _models.Count ? _models[InHand] : null;
            if (held != null && posed)
            {
                if (_rightHand != null) _rightHand.Solve(held.GetGrip(WeaponGrip.RightHand), 1f);
                if (_leftHand != null) _leftHand.Solve(held.GetGrip(WeaponGrip.LeftHand), 1f);
            }

            SceneView.RepaintAll();
        }

        private void PlaceInHand(WeaponModel model, WeaponArchetype archetype)
        {
            Transform hand = _mounts.RightHandPoint;
            if (hand == null)
                return;

            model.gameObject.SetActive(true);
            Vector3 position = hand.position;
            Quaternion rotation = hand.rotation;

            // The weapon's in-hand offset and rotation, as the draw animation applies them (turning
            // the offset point), without touching the transforms.
            Transform offsetPoint = _mounts.InHandOffsetPoint;
            if (offsetPoint != null && archetype != null && hand.IsChildOf(offsetPoint) && offsetPoint.parent != null)
            {
                Quaternion space = offsetPoint.parent.rotation;
                Quaternion turn = space * Quaternion.Euler(archetype.InHandRotation) * Quaternion.Inverse(space);
                Vector3 pivot = offsetPoint.position + offsetPoint.parent.TransformVector(archetype.InHandOffset - offsetPoint.localPosition);
                position = pivot + turn * (hand.position - offsetPoint.position);
                rotation = turn * rotation;
            }

            model.transform.SetPositionAndRotation(position, rotation);
            if (Aiming)
                AimDownSight(model);
        }

        /// <summary>Same solve as <see cref="WeaponAimAlignment"/> at full weight (no lean): barrel down the eye's view, sight on the eye.</summary>
        private void AimDownSight(WeaponModel model)
        {
            WeaponSightPoint sight = model.Sights.Count > 0 ? model.Sights[0] : null;
            if (sight == null || !TryGetEye(out Vector3 eye, out Quaternion view))
                return;

            Transform root = model.transform;
            Quaternion barrelInModel = Quaternion.Inverse(root.rotation) * Quaternion.LookRotation(model.Muzzle.forward, root.up);
            root.rotation = view * Quaternion.Euler(sight.Rotation) * Quaternion.Inverse(barrelInModel);
            root.position += eye - sight.transform.position;
        }

        private WeaponMount FreeMount(WeaponArchetype archetype, HashSet<WeaponMount> used)
        {
            WeaponMount[] preferred = archetype != null && archetype.Class != null ? archetype.Class.PreferredMounts : null;
            if (preferred == null)
                return null;

            foreach (WeaponMount mount in preferred)
            {
                Transform point = mount != null ? _mounts.GetPoint(mount) : null;
                if (point != null && used.Add(mount))
                    return mount;
            }

            // All taken: share one, as the carrier does.
            foreach (WeaponMount mount in preferred)
            {
                if (mount != null && _mounts.GetPoint(mount) != null)
                    return mount;
            }

            return null;
        }
    }
}
