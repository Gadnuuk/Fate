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
    /// </summary>
    public class WeaponModel : MonoBehaviour
    {
        [Header("Grips")]
        [SerializeField] private Transform rightHandGrip;
        [SerializeField] private Transform leftHandGrip;
        [SerializeField] private Transform rightHandguardGrip;
        [SerializeField] private Transform leftHandguardGrip;

        [Header("Sights (first is the default)")]
        [SerializeField] private List<WeaponSightPoint> sights = new();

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

        private Vector3 _boltRest;
        private Coroutine _boltRoutine;

        public IReadOnlyList<WeaponSightPoint> Sights => sights;
        public Transform Muzzle => muzzle != null ? muzzle : transform;
        public Transform CasingPort => casingPort;
        public AudioSource AudioSource => audioSource;
        public Transform Magazine => magazine;

        /// <summary>Plays a one-shot on the weapon's audio source, if it has both.</summary>
        public void PlaySound(AudioClip clip)
        {
            if (clip != null && audioSource != null)
                audioSource.PlayOneShot(clip);
        }

        private void Awake()
        {
            if (bolt != null)
                _boltRest = bolt.localPosition;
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
