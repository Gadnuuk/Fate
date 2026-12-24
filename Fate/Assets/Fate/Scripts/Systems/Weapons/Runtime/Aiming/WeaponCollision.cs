using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Weapon pose layer that keeps the weapon out of walls: a sphere cast along the view finds
    /// how much room there is in front. Close to a wall the weapon slides back toward the body;
    /// closer still it's lowered. <see cref="IsBlocked"/> tells aiming to let go and
    /// <see cref="IsLowered"/> can stop firing.
    ///
    /// Ported from the FPS/TPS kit's WeaponCollisionRig, with: a sphere cast instead of a thin
    /// line; the character's own colliders skipped by hierarchy (the kit returned early on any
    /// "HitBox" hit, freezing the weapon in place); and it can block firing when lowered.
    /// Lengths come from the held weapon's stats.
    /// </summary>
    public class WeaponCollision : MonoBehaviour, IWeaponPoseLayer
    {
        [Tooltip("Where the check starts - normally a point at the head.")]
        [SerializeField] private Transform rayStartPoint;

        [Tooltip("The view - the check runs along its forward.")]
        [SerializeField] private Transform viewOrienter;

        [SerializeField] private LayerMask collisionMask = 1;
        [SerializeField] private float castRadius = 0.04f;

        [SerializeField] private WeaponSwitcher switcher;

        [Header("Lowered pose")]
        [SerializeField] private Vector3 loweredPosition = new(0f, -0.2f, -0.2f);
        [SerializeField] private Vector3 loweredRotation = new(80f, -90f, 0f);

        [Tooltip("How quickly the weapon moves between poses. Higher = snappier.")]
        [SerializeField] private float changeRate = 7f;

        private Transform _self;
        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;

        /// <summary>True while anything is in front of the weapon.</summary>
        public bool IsBlocked { get; private set; }

        /// <summary>True while the weapon is lowered (too close to pull back).</summary>
        public bool IsLowered { get; private set; }

        private void Awake()
        {
            var character = GetComponentInParent<CharacterController>();
            _self = character != null ? character.transform : transform.root;
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            Vector3 targetPosition = Vector3.zero;
            Quaternion targetRotation = Quaternion.identity;
            IsBlocked = false;
            IsLowered = false;

            CarriedWeapon weapon = switcher != null ? switcher.Current : null;
            float detectionLength = weapon != null ? weapon.Stats.wallCheckLength : 0f;
            float maxPullBack = weapon != null ? weapon.Stats.wallMaxPullBack : 0f;
            Vector3 rayOffset = weapon != null ? weapon.Archetype.InHandOffset +new Vector3(0f, 0.05f, 0f) : Vector3.zero;

            if (rayStartPoint != null && viewOrienter != null && detectionLength > 0f)
            {
                Vector3 forward = viewOrienter.forward;
                Vector3 start = rayStartPoint.position - forward * 0.1f + viewOrienter.right * rayOffset.x + viewOrienter.up * rayOffset.y;

                if (CharacterPhysics.SphereCast(_self, new Ray(start, forward), castRadius, detectionLength, collisionMask, out RaycastHit hit))
                {
                    IsBlocked = true;
                    float room = Vector3.Distance(start, hit.point);

                    if (room > detectionLength - maxPullBack)
                    {
                        targetPosition = new Vector3(0f, 0f, -(detectionLength - room) * 1.2f);
                    }
                    else
                    {
                        IsLowered = true;
                        targetPosition = loweredPosition;
                        targetRotation = Quaternion.Euler(loweredRotation);
                    }
                }
            }

            float t = 1f - Mathf.Exp(-changeRate * deltaTime);
            _position = Vector3.Lerp(_position, targetPosition, t);
            _rotation = Quaternion.Slerp(_rotation, targetRotation, t);

            position += rotation * _position;
            rotation *= _rotation;
        }
    }
}
