using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Two-bone arm IK that puts a hand on a target (a grip point on the weapon), with an optional
    /// elbow hint so the elbow bends a predictable way. Runs after the weapon has been posed, so
    /// the hand lands on where the gun is this frame - which Unity's built-in Animator IK can't do.
    ///
    /// Ported from the FPS/TPS kit's HandIK, with: shoulder/elbow/hand found from the Humanoid
    /// avatar (correct even with twist bones in between, which the kit's parent-of-parent walk
    /// wasn't) and the elbow hint. Driven by <see cref="CharacterRigRunner"/>; whatever the hand is
    /// holding (e.g. the weapon switcher) sets <see cref="Target"/> and <see cref="Weight"/>.
    /// </summary>
    public class CharacterHandIK : MonoBehaviour
    {
        [SerializeField] private Animator animator;

        [Tooltip("Which hand: LeftHand or RightHand.")]
        [SerializeField] private HumanBodyBones hand = HumanBodyBones.LeftHand;

        [SerializeField] private Transform target;

        [Tooltip("Optional. The elbow bends toward this point.")]
        [SerializeField] private Transform elbowHint;

        [Tooltip("Offset from the target, in the target's space.")]
        [SerializeField] private Vector3 positionOffset;

        [Range(0f, 1f)] [SerializeField] private float weight = 1f;
        [Range(0f, 1f)] [SerializeField] private float positionWeight = 1f;
        [Range(0f, 1f)] [SerializeField] private float rotationWeight = 1f;

        private Transform _upper, _lower, _end;

        public Transform Target { get => target; set => target = value; }
        public float Weight { get => weight; set => weight = Mathf.Clamp01(value); }

        private void Awake() => ResolveBones();

        /// <summary>Looks the arm bones up again, e.g. after swapping the character model.</summary>
        public void ResolveBones()
        {
            if (animator == null || !animator.isHuman)
                return;

            bool left = hand == HumanBodyBones.LeftHand;
            _upper = animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            _lower = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            _end = animator.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> once the weapon is in place.</summary>
        public void Solve()
        {
            if (target == null || _upper == null || _lower == null || _end == null || weight <= 0f)
                return;

            Quaternion endTargetRotation = target.rotation;
            Vector3 offset = target.right * positionOffset.x + target.up * positionOffset.y + target.forward * positionOffset.z;
            Vector3 goal = Vector3.Lerp(_end.position, target.position + offset, positionWeight * weight);

            SolveTwoBone(goal);

            if (elbowHint != null)
                AimElbow(goal);

            _end.rotation = Quaternion.Lerp(_end.rotation, endTargetRotation, rotationWeight * weight);
        }

        private void SolveTwoBone(Vector3 goal)
        {
            Vector3 a = _upper.position;
            Vector3 b = _lower.position;
            Vector3 c = _end.position;

            Vector3 ab = b - a;
            Vector3 bc = c - b;

            // Bend the elbow so shoulder->hand is as long as shoulder->goal...
            float currentAngle = TriangleAngle((c - a).magnitude, ab, bc);
            float goalAngle = TriangleAngle((goal - a).magnitude, ab, bc);
            Vector3 bendAxis = Vector3.Cross(ab, bc);
            if (bendAxis.sqrMagnitude < 1e-8f)
                bendAxis = _upper.right; // arm dead straight: pick any sensible axis
            _lower.rotation = Quaternion.AngleAxis((currentAngle - goalAngle) * Mathf.Rad2Deg, bendAxis.normalized) * _lower.rotation;

            // ...then swing the whole arm from the shoulder to point at the goal.
            _upper.rotation = Quaternion.FromToRotation(_end.position - a, goal - a) * _upper.rotation;
        }

        /// <summary>Spins the solved arm around the shoulder->goal line so the elbow faces the hint.</summary>
        private void AimElbow(Vector3 goal)
        {
            Vector3 shoulder = _upper.position;
            Vector3 axis = goal - shoulder;
            if (axis.sqrMagnitude < 1e-8f)
                return;
            axis.Normalize();

            Vector3 elbowDir = Vector3.ProjectOnPlane(_lower.position - shoulder, axis);
            Vector3 hintDir = Vector3.ProjectOnPlane(elbowHint.position - shoulder, axis);
            if (elbowDir.sqrMagnitude < 1e-8f || hintDir.sqrMagnitude < 1e-8f)
                return;

            float angle = Vector3.SignedAngle(elbowDir, hintDir, axis);
            _upper.rotation = Quaternion.AngleAxis(angle * weight, axis) * _upper.rotation;
        }

        private static float TriangleAngle(float opposite, Vector3 side1, Vector3 side2)
        {
            float a = side1.magnitude;
            float b = side2.magnitude;
            float cos = Mathf.Clamp((a * a + b * b - opposite * opposite) / (a * b) / 2f, -1f, 1f);
            return Mathf.Acos(cos);
        }
    }
}
