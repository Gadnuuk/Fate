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

        [Tooltip("Offset from the target, in the target's space. Corrects for this body's hand (set from the body profile).")]
        [SerializeField] private Vector3 positionOffset;

        [Tooltip("Hand rotation relative to the target, in degrees. Corrects for this body's hand bone axes (set from the body profile).")]
        [SerializeField] private Vector3 rotationOffset;

        [Range(0f, 1f)] [SerializeField] private float weight = 1f;
        [Range(0f, 1f)] [SerializeField] private float positionWeight = 1f;
        [Range(0f, 1f)] [SerializeField] private float rotationWeight = 1f;

        private Transform _upper, _lower, _end;

        // The arm's pose from just before the last solve - what the animation put there, and what
        // anything placed before the IK (e.g. the gun on the hand slot) was placed from.
        private readonly Vector3[] _unsolvedPositions = new Vector3[3];
        private readonly Quaternion[] _unsolvedRotations = new Quaternion[3];
        private bool _hasUnsolved;

        public Transform Target { get => target; set => target = value; }
        public float Weight { get => weight; set => weight = Mathf.Clamp01(value); }

        /// <summary>LeftHand or RightHand.</summary>
        public HumanBodyBones Hand => hand;

        /// <summary>Diagnostics: how far the hand ended up from its goal after the last solve, in metres.</summary>
        public float LastGoalError { get; private set; }

        /// <summary>Diagnostics: shoulder-to-goal distance over arm length at the last solve. 1 or more = out of reach.</summary>
        public float LastReach { get; private set; }

        public Vector3 PositionOffset => positionOffset;
        public Vector3 RotationOffset => rotationOffset;

        /// <summary>Where the hand goes relative to a grip: position in the grip's space, rotation in degrees.</summary>
        public void SetGripOffset(Vector3 position, Vector3 rotation)
        {
            positionOffset = position;
            rotationOffset = rotation;
        }

        /// <summary>The pose the hand is solved to for <paramref name="grip"/> (for tools).</summary>
        public void GoalFor(Transform grip, out Vector3 position, out Quaternion rotation)
        {
            position = grip.position + grip.rotation * positionOffset;
            rotation = grip.rotation * Quaternion.Euler(rotationOffset);
        }

        /// <summary>
        /// The world pose <paramref name="bone"/> (upper arm, lower arm or hand) had just before the
        /// last solve. Tools converting a world position into a socket on an IK'd bone need this:
        /// the socket is applied to the animated bone, not the IK-bent one, so using the bent pose
        /// makes the gun and the hand chase each other.
        /// </summary>
        public bool TryGetUnsolvedPose(Transform bone, out Vector3 position, out Quaternion rotation)
        {
            int index = !_hasUnsolved || bone == null ? -1 : bone == _upper ? 0 : bone == _lower ? 1 : bone == _end ? 2 : -1;
            position = index >= 0 ? _unsolvedPositions[index] : default;
            rotation = index >= 0 ? _unsolvedRotations[index] : default;
            return index >= 0;
        }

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
        public void Solve() => Solve(target, weight);

        /// <summary>
        /// Solves toward <paramref name="goalTarget"/> at <paramref name="goalWeight"/> without
        /// touching <see cref="Target"/> / <see cref="Weight"/> (e.g. editor previews, which must
        /// not change the prefab).
        /// </summary>
        public void Solve(Transform goalTarget, float goalWeight)
        {
            if (_upper == null)
                ResolveBones();
            if (goalTarget == null || _upper == null || _lower == null || _end == null || goalWeight <= 0f)
            {
                _hasUnsolved = false;
                LastGoalError = LastReach = 0f;
                return;
            }

            _unsolvedPositions[0] = _upper.position; _unsolvedRotations[0] = _upper.rotation;
            _unsolvedPositions[1] = _lower.position; _unsolvedRotations[1] = _lower.rotation;
            _unsolvedPositions[2] = _end.position; _unsolvedRotations[2] = _end.rotation;
            _hasUnsolved = true;

            GoalFor(goalTarget, out Vector3 goalPosition, out Quaternion endTargetRotation);
            Vector3 goal = Vector3.Lerp(_end.position, goalPosition, positionWeight * goalWeight);

            SolveTwoBone(goal);

            if (elbowHint != null)
                AimElbow(goal, goalWeight);

            _end.rotation = Quaternion.Lerp(_end.rotation, endTargetRotation, rotationWeight * goalWeight);

            float armLength = Vector3.Distance(_upper.position, _lower.position) + Vector3.Distance(_lower.position, _end.position);
            LastReach = armLength > 0f ? Vector3.Distance(_upper.position, goalPosition) / armLength : 0f;
            LastGoalError = Vector3.Distance(_end.position, goalPosition);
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
        private void AimElbow(Vector3 goal, float goalWeight)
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
            _upper.rotation = Quaternion.AngleAxis(angle * goalWeight, axis) * _upper.rotation;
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
