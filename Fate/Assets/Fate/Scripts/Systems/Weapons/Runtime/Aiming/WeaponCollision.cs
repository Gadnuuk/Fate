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

        [Header("Stability")]
        [Tooltip("How quickly the measured room shrinks when something gets closer. Higher = reacts to walls sooner.")]
        [SerializeField] private float closingRate = 30f;

        [Tooltip("How quickly the measured room grows back when the way clears. Lower = steadier near edges and corners.")]
        [SerializeField] private float openingRate = 5f;

        [Tooltip("Dead band (metres) around the blocked and lowered thresholds, so grazing a corner or walking with the head bobbing can't flick between poses.")]
        [SerializeField] private float hysteresis = 0.04f;

        private Transform _self;
        private Vector3 _position;
        private Quaternion _rotation = Quaternion.identity;
        private float _room = float.MaxValue;

        /// <summary>True while anything is in front of the weapon (it's being pulled back or lowered).</summary>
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

            CarriedWeapon weapon = switcher != null ? switcher.Current : null;
            float detectionLength = weapon != null ? weapon.Stats.wallCheckLength : 0f;
            float maxPullBack = weapon != null ? weapon.Stats.wallMaxPullBack : 0f;
            Vector3 rayOffset = weapon != null ? weapon.Archetype.InHandOffset +new Vector3(0f, 0.05f, 0f) : Vector3.zero;

            if (rayStartPoint != null && viewOrienter != null && detectionLength > 0f)
            {
                Vector3 forward = viewOrienter.forward;
                Vector3 start = rayStartPoint.position - forward * 0.1f + viewOrienter.right * rayOffset.x + viewOrienter.up * rayOffset.y;

                float measured = CharacterPhysics.SphereCast(_self, new Ray(start, forward), castRadius, detectionLength, collisionMask, out RaycastHit hit)
                    ? Vector3.Distance(start, hit.point)
                    : detectionLength;

                // Shrink fast (don't clip into a wall you walk up to), grow back slowly: the cast
                // starts at the hand, which bobs with the walk and moves with the lean, so near an
                // edge it hits and misses on alternate frames.
                _room = Mathf.Min(_room, detectionLength);
                float rate = measured < _room ? closingRate : openingRate;
                _room = Mathf.Lerp(_room, measured, 1f - Mathf.Exp(-rate * deltaTime));

                // Thresholds with a dead band: entering a state needs the room to pass the line by
                // `hysteresis`, and leaving it needs the room to come back past it the other way.
                float lowerLine = detectionLength - maxPullBack;
                IsLowered = IsLowered ? _room < lowerLine + hysteresis : _room < lowerLine - hysteresis;
                IsBlocked = IsLowered || (IsBlocked ? _room < detectionLength - 0.001f : _room < detectionLength - hysteresis);

                if (IsLowered)
                {
                    targetPosition = loweredPosition;
                    targetRotation = Quaternion.Euler(loweredRotation);
                }
                else if (IsBlocked)
                {
                    float pull = Mathf.Clamp(detectionLength - _room, 0f, maxPullBack);
                    targetPosition = new Vector3(0f, 0f, -pull * 1.2f);
                }
            }
            else
            {
                _room = float.MaxValue;
                IsBlocked = false;
                IsLowered = false;
            }

            float t = 1f - Mathf.Exp(-changeRate * deltaTime);
            _position = Vector3.Lerp(_position, targetPosition, t);
            _rotation = Quaternion.Slerp(_rotation, targetRotation, t);

            position += rotation * _position;
            rotation *= _rotation;
        }
    }
}
