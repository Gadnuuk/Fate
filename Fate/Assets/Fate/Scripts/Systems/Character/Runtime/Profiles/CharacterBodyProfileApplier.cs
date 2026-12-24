using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Applies a <see cref="CharacterBodyProfile"/> to this pawn: puts each bound helper transform
    /// on its Humanoid bone at the profile's local pose, and sizes the collider. Runs on spawn and
    /// again whenever the profile changes, so live tuning shows immediately.
    ///
    /// The helper transforms stay in the prefab (everything else keeps referencing them); the
    /// profile just owns their placement. Set up by Fate → Tools → Character Creator (Edit tab).
    /// </summary>
    [DefaultExecutionOrder(-100)] // before anything reads the helpers or the collider
    public class CharacterBodyProfileApplier : MonoBehaviour
    {
        /// <summary>A profile socket name and the transform it places on this pawn.</summary>
        [Serializable]
        public struct Binding
        {
            public string name;
            public Transform transform;
        }

        [SerializeField] private CharacterBodyProfile profile;
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterMotor motor;
        [SerializeField] private List<Binding> bindings = new();

        [Tooltip("Optional - found among the children if empty.")]
        [SerializeField] private CharacterHandIK rightHandIK;

        [Tooltip("Optional - found among the children if empty.")]
        [SerializeField] private CharacterHandIK leftHandIK;

        private CharacterBodyProfile _subscribed;

        public CharacterBodyProfile Profile
        {
            get => profile;
            set
            {
                profile = value;
                Subscribe();
                Apply();
            }
        }

        public Animator Animator => animator;

        /// <summary>The right or left hand IK (found among the children if not assigned).</summary>
        public CharacterHandIK HandIK(HumanBodyBones hand)
        {
            CharacterHandIK assigned = hand == HumanBodyBones.RightHand ? rightHandIK : leftHandIK;
            if (assigned != null)
                return assigned;

            foreach (CharacterHandIK ik in GetComponentsInChildren<CharacterHandIK>(true))
            {
                if (ik.Hand == hand)
                {
                    if (hand == HumanBodyBones.RightHand) rightHandIK = ik; else leftHandIK = ik;
                    return ik;
                }
            }

            return null;
        }
        public IReadOnlyList<Binding> Bindings => bindings;

        private void Awake() => Apply();

        private void OnEnable() => Subscribe();

        private void OnDisable()
        {
            if (_subscribed != null)
                _subscribed.Changed -= Apply;
            _subscribed = null;
        }

        private void Subscribe()
        {
            if (_subscribed == profile)
                return;
            if (_subscribed != null)
                _subscribed.Changed -= Apply;
            _subscribed = isActiveAndEnabled ? profile : null;
            if (_subscribed != null)
                _subscribed.Changed += Apply;
        }

        /// <summary>The transform bound to a socket, or null.</summary>
        public Transform Find(string pointName)
        {
            foreach (Binding binding in bindings)
            {
                if (binding.name == pointName)
                    return binding.transform;
            }

            return null;
        }

        /// <summary>Places the helpers and sizes the collider from the profile.</summary>
        public void Apply()
        {
            if (profile == null || this == null)
                return;

            foreach (Binding binding in bindings)
            {
                CharacterBodyProfile.Socket point = binding.transform != null ? profile.Find(binding.name) : null;
                if (point == null)
                    continue;

                Transform bone = animator != null && animator.isHuman ? animator.GetBoneTransform(point.bone) : null;
                if (bone != null && binding.transform.parent != bone)
                    binding.transform.SetParent(bone, false);
                binding.transform.SetLocalPositionAndRotation(point.position, point.Rotation);
            }

            if (profile.HandGripsSet)
            {
                CharacterHandIK right = HandIK(HumanBodyBones.RightHand);
                CharacterHandIK left = HandIK(HumanBodyBones.LeftHand);
                if (right != null) right.SetGripOffset(profile.RightHandGrip.position, profile.RightHandGrip.rotation);
                if (left != null) left.SetGripOffset(profile.LeftHandGrip.position, profile.LeftHandGrip.rotation);
            }

            if (motor != null)
            {
                motor.SetColliderSize(profile.ColliderHeight, profile.ColliderRadius, profile.CrouchColliderHeight);
            }
            else if (TryGetComponent(out CharacterController controller))
            {
                controller.height = profile.ColliderHeight;
                controller.radius = profile.ColliderRadius;
                controller.center = new Vector3(controller.center.x, profile.ColliderHeight / 2f, controller.center.z);
            }
        }

#if UNITY_EDITOR
        /// <summary>Editor setup (Character Creator).</summary>
        public void Configure(CharacterBodyProfile bodyProfile, Animator bodyAnimator, CharacterMotor bodyMotor, List<Binding> pointBindings)
        {
            profile = bodyProfile;
            animator = bodyAnimator;
            motor = bodyMotor;
            bindings = pointBindings;
        }
#endif
    }
}
