using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Weapon pose layer that brings the active sight up to the eye while aiming down sights:
    /// moves the weapon so the sight sits exactly on <see cref="eyePoint"/>, turned by the sight's
    /// own rotation (for canted sights), easing in and out. Put it first in the
    /// <see cref="WeaponPoseStack"/> so sway and recoil still move the weapon while aiming.
    ///
    /// Replaces the FPS/TPS kit's TransformToTargetRig + WeaponSightPositionGetter. The kit
    /// assumed the sight's axes lined up with the weapon pivot's; this solves it properly.
    /// <see cref="WeaponAimDownSights"/> decides when to aim and with which sight.
    /// </summary>
    public class WeaponAimAlignment : MonoBehaviour, IWeaponPoseLayer
    {
        [Tooltip("Where the sight should end up - the camera position (normally the look pivot).")]
        [SerializeField] private Transform eyePoint;

        [Tooltip("How quickly the weapon comes up to / drops from the eye. Higher = snappier.")]
        [SerializeField] private float speed = 20f;

        [Tooltip("Optional. While the weapon is blocked by a wall, it isn't brought to the eye.")]
        [SerializeField] private WeaponCollision collision;

        private WeaponSightPoint _sight;
        private bool _aiming;

        /// <summary>0 = hip, 1 = fully aligned.</summary>
        public float Weight { get; private set; }

        /// <summary>Starts or stops bringing <paramref name="sight"/> to the eye.</summary>
        public void SetAiming(bool aiming, WeaponSightPoint sight)
        {
            _aiming = aiming && sight != null;
            if (sight != null)
                _sight = sight;
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            bool blocked = collision != null && collision.IsBlocked;
            float target = _aiming && !blocked ? 1f : 0f;
            Weight = Mathf.Abs(Weight - target) > 0.001f
                ? Mathf.Lerp(Weight, target, 1f - Mathf.Exp(-speed * deltaTime))
                : target;

            if (Weight <= 0f || _sight == null || eyePoint == null)
                return;

            Transform node = stack.Node;
            Transform parent = node.parent;

            // Where the sight is relative to the node doesn't depend on the node's pose, so it can
            // be read from last frame's transforms.
            Vector3 sightInNode = node.InverseTransformPoint(_sight.transform.position);
            Vector3 eye = parent != null ? parent.InverseTransformPoint(eyePoint.position) : eyePoint.position;

            Quaternion aimedRotation = rotation * Quaternion.Euler(_sight.Rotation);
            Vector3 aimedPosition = eye - aimedRotation * sightInNode;

            rotation = Quaternion.Slerp(rotation, aimedRotation, Weight);
            position = Vector3.Lerp(position, aimedPosition, Weight);
        }
    }
}
