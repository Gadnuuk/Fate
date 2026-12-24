using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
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
    /// preview guns are DontSave objects outside the prefab.
    /// </summary>
    internal sealed class WeaponTuningPreview
    {
        private readonly List<WeaponModel> _models = new();
        private readonly List<WeaponMount> _modelMounts = new();
        private WeaponCarrier _carrier;
        private CharacterWeaponMounts _mounts;
        private Animator _animator;
        private CharacterHandIK _rightHand, _leftHand;

        public WeaponArchetype[] Weapons { get; private set; } = new WeaponArchetype[0];
        public AnimationClip[] Clips { get; private set; } = new AnimationClip[0];
        public int InHand { get; set; }
        public string ClipName { get; set; }
        public float ClipTime { get; set; }
        public bool Running { get; private set; }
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
            WeaponModel held = Running && InHand < _models.Count ? _models[InHand] : null;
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

            Clips = _animator != null && _animator.runtimeAnimatorController != null
                ? _animator.runtimeAnimatorController.animationClips.Where(c => c != null).Distinct().OrderBy(c => c.name).ToArray()
                : new AnimationClip[0];

            if (Clips.All(c => c.name != ClipName) && Clips.Length > 0)
            {
                ClipName = (Clips.FirstOrDefault(c => c.name.Contains("Aim_C_Idle"))
                            ?? Clips.FirstOrDefault(c => c.name.Contains("Idle"))
                            ?? Clips[0]).name;
            }

            InHand = Mathf.Clamp(InHand, 0, Mathf.Max(0, Weapons.Length - 1));
            return _mounts != null && Weapons.Length > 0;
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

            if (_animator != null && !AnimationMode.InAnimationMode())
                AnimationMode.StartAnimationMode();

            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += HandlePlayMode;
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

            foreach (WeaponModel model in _models)
            {
                if (model != null)
                    Object.DestroyImmediate(model.gameObject);
            }

            _models.Clear();
            _modelMounts.Clear();
            if (AnimationMode.InAnimationMode())
                AnimationMode.StopAnimationMode();
            Running = false;
            SceneView.RepaintAll();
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
            WeaponModel held = InHand < _models.Count ? _models[InHand] : null;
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

            // The weapon's in-hand offset, as the draw animation applies it, without touching the transform.
            Transform offsetPoint = _mounts.InHandOffsetPoint;
            if (offsetPoint != null && archetype != null && hand.IsChildOf(offsetPoint) && offsetPoint.parent != null)
                position += offsetPoint.parent.TransformVector(archetype.InHandOffset - offsetPoint.localPosition);

            model.transform.SetPositionAndRotation(position, hand.rotation);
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
