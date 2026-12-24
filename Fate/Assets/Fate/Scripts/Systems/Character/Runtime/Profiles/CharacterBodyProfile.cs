using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Tuning that depends on a character's body (its model and proportions): where things attach
    /// to the skeleton - the gun in the hand, holstered weapon mounts, camera anchors - and the
    /// collider size. Shared by every pawn using the same body; applied by
    /// <see cref="CharacterBodyProfileApplier"/>.
    ///
    /// Being an asset, changes made while playing (e.g. from Fate → Tools → Character Creator (Edit tab)) are
    /// kept after Play mode stops - tune live, with animation and IK running.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Character/Body Profile", fileName = "BodyProfile")]
    public class CharacterBodyProfile : ScriptableObject
    {
        /// <summary>A helper transform parented to a Humanoid bone, by name.</summary>
        [Serializable]
        public class Socket
        {
            [Tooltip("Name of the transform on the pawn (e.g. RightHandSlotPivot).")]
            public string name;

            [Tooltip("Humanoid bone it hangs from.")]
            public HumanBodyBones bone = HumanBodyBones.Hips;

            [Tooltip("Local position relative to the bone.")]
            public Vector3 position;

            [Tooltip("Local rotation relative to the bone (degrees).")]
            public Vector3 rotation;

            public Quaternion Rotation => Quaternion.Euler(rotation);
        }

        /// <summary>
        /// Where a hand sits relative to a weapon grip - corrects for this body's hand size and bone
        /// axes. One offset per hand fits every gun because grips share one axis convention (see
        /// <c>WeaponModel</c>).
        /// </summary>
        [Serializable]
        public struct HandGrip
        {
            [Tooltip("Hand position relative to the grip, in the grip's space.")]
            public Vector3 position;

            [Tooltip("Hand rotation relative to the grip (degrees).")]
            public Vector3 rotation;
        }

        [FormerlySerializedAs("attachmentPoints")]
        [SerializeField] private List<Socket> sockets = new();

        [Header("Hands on grips")]
        [Tooltip("Off: the pawn keeps its hand IK offsets. On: the offsets below are applied (set by capturing them in the Character Creator).")]
        [SerializeField] private bool handGripsSet;
        [SerializeField] private HandGrip rightHandGrip;
        [SerializeField] private HandGrip leftHandGrip;

        [Header("Collider")]
        [SerializeField] private float colliderHeight = 1.8f;
        [SerializeField] private float colliderRadius = 0.3f;
        [SerializeField] private float crouchColliderHeight = 1f;

        public List<Socket> Sockets => sockets;
        public bool HandGripsSet { get => handGripsSet; set => handGripsSet = value; }
        public HandGrip RightHandGrip { get => rightHandGrip; set => rightHandGrip = value; }
        public HandGrip LeftHandGrip { get => leftHandGrip; set => leftHandGrip = value; }
        public float ColliderHeight { get => colliderHeight; set => colliderHeight = value; }
        public float ColliderRadius { get => colliderRadius; set => colliderRadius = value; }
        public float CrouchColliderHeight { get => crouchColliderHeight; set => crouchColliderHeight = value; }

        /// <summary>Raised when values change (Inspector, tools) so pawns using it update live.</summary>
        public event Action Changed;

        public Socket Find(string pointName)
        {
            foreach (Socket point in sockets)
            {
                if (point.name == pointName)
                    return point;
            }

            return null;
        }

        /// <summary>Tells pawns using this profile to re-apply it (call after changing it from code).</summary>
        public void NotifyChanged() => Changed?.Invoke();

        private void OnValidate() => Changed?.Invoke();
    }
}
