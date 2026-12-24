using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>Points on a weapon a hand can grip.</summary>
    public enum WeaponGrip
    {
        /// <summary>Right hand on the pistol grip.</summary>
        RightHand,

        /// <summary>Left hand on the foregrip.</summary>
        LeftHand,

        /// <summary>Right hand on the handguard (used mid-draw by some animations).</summary>
        RightHandguard,

        /// <summary>Left hand on the handguard.</summary>
        LeftHandguard,
    }

    /// <summary>
    /// The visible weapon: grip points for the hands, sights, muzzle, casing port and moving bolt.
    /// Lives on the root of a weapon's model prefab; everything about how the weapon behaves is in
    /// its <see cref="WeaponArchetype"/> / <see cref="WeaponInstance"/>, not here.
    ///
    /// Replaces the FPS/TPS kit's Weapon (model half), WeaponPoint, WeaponSight and BoltAnimation.
    ///
    /// <para><b>Grip axis convention.</b> Every grip transform follows the same axes, so one body
    /// profile's hand offset (<c>CharacterBodyProfile</c>) fits every gun:</para>
    /// <list type="bullet">
    /// <item>Origin: where the centre of the palm sits.</item>
    /// <item>+Z (blue): toward the muzzle.</item>
    /// <item>+Y (green): up the grip, toward the top of the gun. On a raked pistol grip it tilts
    /// with the rake (and +Z tilts with it); on a handguard or foregrip it points straight up.</item>
    /// <item>+X (red): the gun's right.</item>
    /// </list>
    /// <para>Left and right grips use the same axes; the body profile handles which hand it is. A
    /// grip with no rake has the same rotation as the gun. The gun carries how the grip is shaped
    /// and angled; the body carries how its hand bone is oriented and sized.</para>
    /// </summary>
    public class WeaponModel : MonoBehaviour
    {
        /// <summary>
        /// A sight attachment on the model: its object, the one sight point you look through, and
        /// where it sits when fitted (on top of the gun). An archetype picks one by name.
        /// </summary>
        [Serializable]
        public class Optic
        {
            public string name;

            [Tooltip("The optic's object - shown only while it's the fitted optic.")]
            public Transform root;

            [Tooltip("The sight point you aim through with this optic.")]
            public WeaponSightPoint sight;

            [Tooltip("Move the optic to the pose below when fitted (otherwise it stays where it is in the model).")]
            public bool setPose;

            [Tooltip("Local position when fitted (relative to the optic's parent).")]
            public Vector3 position;

            [Tooltip("Local rotation when fitted (degrees).")]
            public Vector3 rotation;

            [Tooltip("Rotation applied to the weapon while aiming through it (e.g. z = 45 for a canted optic; 0 when upright).")]
            public Vector3 aimRotation;
        }

        [Tooltip("The mesh object (the art). The Weapon Creator swaps this when changing the mesh; empty = it guesses.")]
        [SerializeField] private Transform meshRoot;

        private const string GripAxes = "Axes: origin at the palm centre, +Z toward the muzzle, +Y up the grip (tilted with any rake), +X the gun's right. Same for both hands.";

        [Header("Grips")]
        [Tooltip("Right hand on the pistol grip. " + GripAxes)]
        [SerializeField] private Transform rightHandGrip;
        [Tooltip("Left hand on the foregrip. " + GripAxes)]
        [SerializeField] private Transform leftHandGrip;
        [Tooltip("Right hand on the handguard (mid-draw). " + GripAxes)]
        [SerializeField] private Transform rightHandguardGrip;
        [Tooltip("Left hand on the handguard. " + GripAxes)]
        [SerializeField] private Transform leftHandguardGrip;

        [Header("Sights")]
        [Tooltip("Sight attachments; the archetype picks which one is fitted. When empty, the first sight below is used.")]
        [SerializeField] private List<Optic> optics = new();

        [Tooltip("Without optics: the first is the sight used.")]
        [SerializeField] private List<WeaponSightPoint> sights = new();

        private readonly List<WeaponSightPoint> _activeSights = new();
        private bool _opticChosen;

        [Header("Firing")]
        [SerializeField] private Transform muzzle;
        [SerializeField] private Transform casingPort;
        [SerializeField] private AudioSource audioSource;

        [Header("Reload")]
        [Tooltip("The magazine. The reload animation moves and hides it; when loading one at a time it's where rounds go in. Optional.")]
        [SerializeField] private Transform magazine;

        [Header("Bolt")]
        [SerializeField] private Transform bolt;

        [Tooltip("How far the bolt travels back on each shot, along its local z.")]
        [SerializeField] private float boltTravel = -0.05f;

        [SerializeField] private float boltBackTime = 0.05f;
        [SerializeField] private float boltReturnTime = 0.2f;

        /// <summary>How the gun hangs on one particular mount (relative to the mount point).</summary>
        [Serializable]
        public struct HolsterPose
        {
            public WeaponMount mount;
            public Vector3 position;
            [Tooltip("Degrees.")]
            public Vector3 rotation;
        }

        /// <summary>A material slot on one of the model's renderers that a finish replaces.</summary>
        [Serializable]
        public struct FinishSlot
        {
            public Renderer renderer;

            [Tooltip("Which of the renderer's materials.")]
            public int materialSlot;

            [Tooltip("Which of the finish's materials goes here.")]
            public int finishMaterial;
        }

        [Header("Finish")]
        [Tooltip("The finish the prefab's materials currently come from (set by the Weapon Creator).")]
        [SerializeField] private WeaponFinish finish;

        [Tooltip("The material slots a finish replaces.")]
        [SerializeField] private List<FinishSlot> finishSlots = new();

        [Header("Placement")]
        [Tooltip("Where this gun sits relative to the character's hand point once drawn - depends on where this mesh's grip is. An archetype can override it.")]
        [SerializeField] private Vector3 inHandOffset;

        [Tooltip("Turns the gun in the hand once drawn (degrees, in the hand point's parent space, about the gun's root). Hip only - aiming down sights lines the gun up from its sight.")]
        [SerializeField] private Vector3 inHandRotation;

        [Tooltip("Offset from the mount point while holstered (relative to the mount), so long and short guns hang right on the same mount.")]
        [SerializeField] private Vector3 holsterPosition;

        [Tooltip("Degrees.")]
        [SerializeField] private Vector3 holsterRotation;

        [Tooltip("A different holster pose on specific mounts.")]
        [SerializeField] private List<HolsterPose> holsterOverrides = new();

        private Vector3 _boltRest;
        private Coroutine _boltRoutine;

        /// <summary>
        /// The sight you can aim through - only ever one: the fitted optic's, or the model's first
        /// sight when it has no optics. Sights elsewhere on the gun can't be looked through.
        /// </summary>
        public IReadOnlyList<WeaponSightPoint> Sights
        {
            get
            {
                if (!_opticChosen)
                    UseOptic(null);
                return _activeSights;
            }
        }

        public IReadOnlyList<Optic> Optics => optics;
        public Transform Muzzle => muzzle != null ? muzzle : transform;
        public Transform CasingPort => casingPort;
        public AudioSource AudioSource => audioSource;
        public Transform Magazine => magazine;
        public Transform MeshRoot => meshRoot;
        public Vector3 InHandOffset => inHandOffset;
        public Vector3 InHandRotation => inHandRotation;

        /// <summary>The holster offset on <paramref name="mount"/>, relative to its mount point.</summary>
        public void GetHolsterPose(WeaponMount mount, out Vector3 position, out Quaternion rotation)
        {
            foreach (HolsterPose pose in holsterOverrides)
            {
                if (pose.mount != null && pose.mount == mount)
                {
                    position = pose.position;
                    rotation = Quaternion.Euler(pose.rotation);
                    return;
                }
            }

            position = holsterPosition;
            rotation = Quaternion.Euler(holsterRotation);
        }

        /// <summary>World pose of this gun hanging on <paramref name="mountPoint"/> (the point for <paramref name="mount"/>).</summary>
        public void HolsteredPose(WeaponMount mount, Transform mountPoint, out Vector3 position, out Quaternion rotation)
        {
            GetHolsterPose(mount, out Vector3 localPosition, out Quaternion localRotation);
            position = mountPoint.position + mountPoint.rotation * localPosition;
            rotation = mountPoint.rotation * localRotation;
        }

        /// <summary>Plays a variation of <paramref name="cue"/> on the weapon's audio source, if it has both.</summary>
        public void PlaySound(WeaponSoundCue cue)
        {
            if (cue != null)
                cue.Play(audioSource);
        }

        public WeaponFinish Finish => finish;
        public IReadOnlyList<FinishSlot> FinishSlots => finishSlots;

        /// <summary>
        /// Re-skins this copy with <paramref name="newFinish"/>: each finish slot's material is
        /// replaced by the finish's material for it. Null does nothing.
        /// </summary>
        public void ApplyFinish(WeaponFinish newFinish)
        {
            if (newFinish == null)
                return;

            foreach (FinishSlot slot in finishSlots)
            {
                if (slot.renderer == null)
                    continue;
                Material[] materials = slot.renderer.sharedMaterials;
                if (slot.materialSlot < 0 || slot.materialSlot >= materials.Length)
                    continue;
                Material material = newFinish.Get(slot.finishMaterial);
                if (material == null)
                    continue;
                materials[slot.materialSlot] = material;
                slot.renderer.sharedMaterials = materials;
            }

            finish = newFinish;
        }

        private void Awake()
        {
            if (bolt != null)
                _boltRest = bolt.localPosition;
        }

        /// <summary>
        /// Fits the optic called <paramref name="opticName"/> (the first optic if empty or unknown):
        /// shows it - posed on the gun if it says so - hides the others, and makes its sight the
        /// only one you can aim through.
        /// </summary>
        public void UseOptic(string opticName)
        {
            _opticChosen = true;
            _activeSights.Clear();

            if (optics.Count == 0)
            {
                if (sights.Count > 0 && sights[0] != null)
                    _activeSights.Add(sights[0]);
                return;
            }

            Optic chosen = optics.Find(o => o.name == opticName) ?? optics[0];
            foreach (Optic optic in optics)
            {
                if (optic.root != null)
                    optic.root.gameObject.SetActive(optic == chosen);
            }

            if (chosen.root != null && chosen.setPose)
                chosen.root.SetLocalPositionAndRotation(chosen.position, Quaternion.Euler(chosen.rotation));
            if (chosen.sight != null)
            {
                chosen.sight.SetRotation(chosen.aimRotation);
                _activeSights.Add(chosen.sight);
            }
        }

        /// <summary>The grip transform, or null if this weapon doesn't have one.</summary>
        public Transform GetGrip(WeaponGrip grip) => grip switch
        {
            WeaponGrip.RightHand => rightHandGrip,
            WeaponGrip.LeftHand => leftHandGrip,
            WeaponGrip.RightHandguard => rightHandguardGrip,
            WeaponGrip.LeftHandguard => leftHandguardGrip,
            _ => null,
        };

        /// <summary>Kicks the bolt back and returns it.</summary>
        public void CycleBolt()
        {
            if (bolt == null || !isActiveAndEnabled)
                return;

            if (_boltRoutine != null)
                StopCoroutine(_boltRoutine);
            _boltRoutine = StartCoroutine(BoltRoutine());
        }

        private IEnumerator BoltRoutine()
        {
            Vector3 back = _boltRest + new Vector3(0f, 0f, boltTravel);

            for (float t = 0f; t < boltBackTime; t += Time.deltaTime)
            {
                bolt.localPosition = Vector3.Lerp(_boltRest, back, t / boltBackTime);
                yield return null;
            }

            for (float t = 0f; t < boltReturnTime; t += Time.deltaTime)
            {
                bolt.localPosition = Vector3.Lerp(back, _boltRest, t / boltReturnTime);
                yield return null;
            }

            bolt.localPosition = _boltRest;
            _boltRoutine = null;
        }
    }
}
