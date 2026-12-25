using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>How the lean input leans the character.</summary>
    public enum LeanInputMode
    {
        /// <summary>Lean while the button is held (the kit's behaviour).</summary>
        Hold,

        /// <summary>Press to lean that way, press the same way again (or the other way) to change.</summary>
        Toggle,
    }

    /// <summary>
    /// Leaning around corners: rolls the upper body around the character's forward axis. A probe
    /// from the head toward the lean side shortens the lean when a wall is in the way. The camera
    /// and weapon follow because they hang off the leaned bones.
    ///
    /// Ported from the FPS/TPS kit's BodySlope_Handler + BodySlopeRig, with: a toggle option;
    /// no leaning while sprinting; a Humanoid bone reference; and network support - on other
    /// players' copies <see cref="CharacterNetworkState"/> sets the lean instead of input (the kit's
    /// lean was never seen by anyone else). Driven by <see cref="CharacterRigRunner"/>.
    /// </summary>
    public class CharacterLean : MonoBehaviour
    {
        [SerializeField] private Animator animator;

        [Tooltip("The bone rolled to lean - normally the chest.")]
        [SerializeField] private HumanoidBoneRef leanBone = new(HumanBodyBones.Chest);

        [Tooltip("Transform whose forward axis the lean rolls around - normally the hips or body.")]
        [SerializeField] private Transform body;

        [SerializeField] private CharacterMotor motor;

        [SerializeField] private LeanInputMode inputMode = LeanInputMode.Hold;
        [SerializeField] private float maxAngle = 35f;

        [Tooltip("How quickly the lean eases toward its target. Higher = snappier.")]
        [SerializeField] private float changeRate = 10f;

        [SerializeField] private bool blockWhileSprinting = true;

        [Header("Wall probe")]
        [Tooltip("Where the sideways wall probe starts - normally a point at the head.")]
        [SerializeField] private Transform probeOrigin;

        [SerializeField] private float probeDistance = 0.5f;
        [SerializeField] private LayerMask probeMask = 1;

        private ICharacterInput _input;
        private Transform _bone;
        private Transform _self;
        private float _toggleDirection;
        private float _previousInputSign;
        private float _networkTarget;

        // Probe origin/direction captured before the lean is applied, in the character's space.
        // Probing from the leaned head made a feedback loop near walls: lean -> head closer ->
        // less clearance -> less lean -> more clearance -> ... which shook the body and the aimed gun.
        private Vector3 _probeLocalPosition;
        private Vector3 _probeLocalSide;
        private bool _hasProbePose;

        /// <summary>The lean being eased toward, -1 (left) .. 1 (right), already shortened by walls.</summary>
        public float Target { get; private set; }

        /// <summary>The current lean, -1 (left) .. 1 (right).</summary>
        public float Amount { get; private set; }

        /// <summary>The roll currently applied to the lean bone, in degrees around the body's forward axis.</summary>
        public float RollDegrees => -Amount * maxAngle;

        /// <summary>When true, input is ignored and the lean follows <see cref="SetNetworkTarget"/> (other players' copies).</summary>
        public bool DrivenExternally { get; set; }

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
            var character = GetComponentInParent<CharacterController>();
            _self = character != null ? character.transform : transform.root;
            _bone = leanBone.Resolve(animator);
        }

        /// <summary>Sets the lean target received over the network.</summary>
        public void SetNetworkTarget(float target) => _networkTarget = Mathf.Clamp(target, -1f, 1f);

        private void Update()
        {
            Target = DrivenExternally ? _networkTarget : InputTarget();
        }

        private float InputTarget()
        {
            float lean = _input.Lean;
            float sign = Mathf.Abs(lean) > 0.5f ? Mathf.Sign(lean) : 0f;

            float wanted;
            if (inputMode == LeanInputMode.Hold)
            {
                wanted = lean;
            }
            else
            {
                if (sign != 0f && _previousInputSign == 0f)
                    _toggleDirection = _toggleDirection == sign ? 0f : sign;
                wanted = _toggleDirection;
            }

            _previousInputSign = sign;

            if (blockWhileSprinting && motor != null && motor.IsSprinting)
            {
                _toggleDirection = 0f;
                return 0f;
            }

            return wanted * WallClearance(wanted);
        }

        /// <summary>1 with nothing beside the head on the lean side, falling toward 0 as a wall gets closer.</summary>
        private float WallClearance(float lean)
        {
            if (probeOrigin == null || lean == 0f)
                return 1f;

            Vector3 origin = _hasProbePose ? _self.TransformPoint(_probeLocalPosition) : probeOrigin.position;
            Vector3 side = _hasProbePose ? _self.TransformDirection(_probeLocalSide) : probeOrigin.right;
            var ray = new Ray(origin, side * Mathf.Sign(lean));
            float distance = probeDistance + 0.01f;
            return CharacterPhysics.Raycast(_self, ray, distance, probeMask, out RaycastHit hit)
                ? Mathf.Clamp01(hit.distance / probeDistance)
                : 1f;
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> after the Animator has posed the character.</summary>
        public void Solve(float deltaTime)
        {
            // The Animator has just posed the body and nothing has leaned it yet: remember where
            // the probe sits unleaned, for next frame's wall check.
            if (probeOrigin != null && body != null)
            {
                _probeLocalPosition = _self.InverseTransformPoint(probeOrigin.position);
                _probeLocalSide = _self.InverseTransformDirection(body.right);
                _hasProbePose = true;
            }

            Amount = Mathf.Abs(Amount - Target) > 0.001f
                ? Mathf.Lerp(Amount, Target, 1f - Mathf.Exp(-changeRate * deltaTime))
                : Target;

            if (_bone == null || body == null || Amount == 0f)
                return;

            // Negative roll around forward leans right (matches the kit's sign).
            _bone.rotation = Quaternion.AngleAxis(RollDegrees, body.forward) * _bone.rotation;
        }
    }
}
