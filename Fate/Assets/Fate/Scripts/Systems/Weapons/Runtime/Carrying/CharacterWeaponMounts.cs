using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Where this character's skeleton puts each <see cref="WeaponMount"/>, and the hand points a
    /// held weapon is placed at. The only per-skeleton part of carrying weapons - a new character
    /// model only needs these transforms.
    /// </summary>
    public class CharacterWeaponMounts : MonoBehaviour
    {
        [Serializable]
        public struct MountPoint
        {
            public WeaponMount mount;
            public Transform point;
        }

        [SerializeField] private MountPoint[] mounts = new MountPoint[0];

        [Header("Hands")]
        [Tooltip("Where a weapon held in the right hand goes - the end of the weapon pose chain.")]
        [SerializeField] private Transform rightHandPoint;

        [Tooltip("Where a weapon sits while the left hand holds it (mid-draw from some mounts).")]
        [SerializeField] private Transform leftHandPoint;

        [Tooltip("Applies the weapon's in-hand offset (moved during draw / put away).")]
        [SerializeField] private Transform inHandOffsetPoint;

        public Transform RightHandPoint => rightHandPoint;
        public Transform LeftHandPoint => leftHandPoint;
        public Transform InHandOffsetPoint => inHandOffsetPoint;

        /// <summary>The transform for <paramref name="mount"/> on this character, or null if it has none.</summary>
        public Transform GetPoint(WeaponMount mount)
        {
            if (mount == null)
                return null;

            foreach (MountPoint point in mounts)
            {
                if (point.mount == mount)
                    return point.point;
            }

            return null;
        }
    }
}
