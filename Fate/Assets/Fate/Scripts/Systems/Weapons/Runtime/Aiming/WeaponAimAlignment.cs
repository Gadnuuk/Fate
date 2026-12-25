using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Weapon pose layer that brings the active sight up to the eye while aiming down sights:
    /// moves the weapon so the sight sits exactly on <see cref="eyePoint"/> and turns it so the
    /// barrel points straight down the view - so the reticle sits on the screen centre, where shots
    /// go, however the gun is held at the hip - plus the sight's own roll (canted sights), easing
    /// in and out. Put it first in the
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

        [Tooltip("Optional. While the weapon is lowered by a wall, it isn't brought to the eye.")]
        [SerializeField] private WeaponCollision collision;

        [Tooltip("Turn the weapon so its barrel points down the view while aiming (needed for the reticle to sit on the screen centre). Off: keep the hold pose's angle (the kit's behaviour).")]
        [SerializeField] private bool matchViewRotation = true;

        [Tooltip("Optional (found on the character if empty). While aiming, the weapon rolls with the lean around the view axis instead of staying upright.")]
        [SerializeField] private CharacterLean lean;

        [Tooltip("How much of the body's lean roll the aimed weapon follows. 1 = same angle as the upper body.")]
        [Range(0f, 1f)]
        [SerializeField] private float leanRollAmount = 1f;

        private WeaponSightPoint _sight;
        private WeaponModel _model;
        private bool _aiming;

        /// <summary>0 = hip, 1 = fully aligned.</summary>
        public float Weight { get; private set; }

        /// <summary>Where the sight is brought to.</summary>
        public Transform EyePoint => eyePoint;

        private void Awake()
        {
            if (lean == null)
            {
                var character = GetComponentInParent<CharacterController>();
                lean = (character != null ? character.transform : transform.root).GetComponentInChildren<CharacterLean>(true);
            }
        }

        /// <summary>Starts or stops bringing <paramref name="sight"/> to the eye.</summary>
        public void SetAiming(bool aiming, WeaponSightPoint sight)
        {
            _aiming = aiming && sight != null;
            if (sight != null)
            {
                _sight = sight;
                _model = sight.GetComponentInParent<WeaponModel>();
            }
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            // Only a lowered weapon leaves the eye. A light pull-back keeps the sight up (the
            // collision layer runs after this one and slides the weapon back along the view).
            bool blocked = collision != null && collision.IsLowered;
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

            Quaternion aimedRotation = matchViewRotation && _model != null
                ? ViewAlignedRotation(node, parent)
                : rotation * Quaternion.Euler(_sight.Rotation);
            Vector3 aimedPosition = eye - aimedRotation * sightInNode;

            rotation = Quaternion.Slerp(rotation, aimedRotation, Weight);
            position = Vector3.Lerp(position, aimedPosition, Weight);
        }

        /// <summary>
        /// The node rotation (in its parent's space) that points the weapon's barrel - the muzzle's
        /// forward, with the model's up - along the eye's view, rolled by the body's lean and the sight's rotation.
        /// </summary>
        private Quaternion ViewAlignedRotation(Transform node, Transform parent)
        {
            Transform muzzle = _model.Muzzle;
            Quaternion barrelWorld = Quaternion.LookRotation(muzzle.forward, _model.transform.up);
            Quaternion barrelInNode = Quaternion.Inverse(node.rotation) * barrelWorld;
            Quaternion eyeInParent = parent != null ? Quaternion.Inverse(parent.rotation) * eyePoint.rotation : eyePoint.rotation;
            // The view doesn't roll when leaning, so roll the weapon around the view axis to match
            // the leaned body (same sign as CharacterLean's roll around the body's forward).
            float roll = lean != null ? lean.RollDegrees * leanRollAmount : 0f;
            Quaternion leanRoll = Quaternion.AngleAxis(roll, Vector3.forward);

            return eyeInParent * leanRoll * Quaternion.Euler(_sight.Rotation) * Quaternion.Inverse(barrelInNode);
        }
    }
}
