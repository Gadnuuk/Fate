using System;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>The movement mode a <see cref="CharacterMotor"/> is in.</summary>
    public enum CharacterMotorState
    {
        Standing,
        Crouching,
        Rolling,
        Airborne,
    }

    /// <summary>
    /// Moves a character with a <see cref="CharacterController"/>: walk/run/sprint, crouch,
    /// sprint-into-roll, jump, falling and sliding off ledges. Pure movement - it drives no
    /// animation (see <see cref="CharacterLocomotionAnimator"/>) and no body rotation (see
    /// <see cref="CharacterBodyYaw"/>); those read its public state.
    ///
    /// Ported from the FPS/TPS kit's CharacterMove + move states, with these changes:
    /// jumping goes straight to <see cref="CharacterMotorState.Airborne"/>; landing keeps your speed
    /// instead of stopping dead; crouch speed eases like the others; the collider's centre finishes
    /// resizing with its height; walk speed is driven by
    /// <see cref="AimWalk"/> (set while aiming down sights) instead of a hidden kit flag.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class CharacterMotor : MonoBehaviour
    {
        [Tooltip("Transform whose yaw defines 'forward' for movement input - normally the look pivot.")]
        [SerializeField] private Transform moveOrienter;

        [Header("Speeds (m/s)")]
        [SerializeField] private float walkSpeed = 1.5f;
        [SerializeField] private float runSpeed = 3f;
        [SerializeField] private float sprintSpeed = 5f;
        [SerializeField] private float crouchSpeed = 1f;

        [Tooltip("How quickly speed eases toward its target. Higher = snappier.")]
        [SerializeField] private float acceleration = 5f;

        [Header("Jump & gravity")]
        [SerializeField] private float gravity = -9.81f;
        [SerializeField] private float jumpHeight = 1f;

        [Tooltip("Downward speed held while grounded so the controller stays snapped to slopes and steps.")]
        [SerializeField] private float groundedStickSpeed = -2f;

        [Header("Roll (crouch while sprinting)")]
        [SerializeField] private float rollDuration = 1.5f;

        [Header("Collider")]
        [SerializeField] private float crouchColliderHeight = 1f;
        [SerializeField] private float colliderResizeTime = 0.3f;

        [Header("Ground check")]
        [SerializeField] private float groundCheckDistance = 0.6f;
        [SerializeField] private LayerMask groundMask = 1;

        [Tooltip("How hard the character is pushed off a ledge it's only partly standing on.")]
        [SerializeField] private float edgeSlipForce = 5f;

        [Tooltip("How far from the centre the ground contact can be before the character starts slipping off the edge.")]
        [SerializeField] private float noSlipDistance = 0.17f;

        private CharacterController _controller;
        private ICharacterInput _input;

        private Vector3 _planarVelocity;
        private float _verticalSpeed;
        private float _currentSpeed;
        private Vector3 _edgeSlipVelocity;

        private Vector3 _rollStartVelocity;
        private float _rollTime;

        private float _standingColliderHeight;
        private float _colliderFromHeight;
        private float _colliderToHeight;
        private float _colliderResizeT = 1f;

        /// <summary>The current movement mode.</summary>
        public CharacterMotorState State { get; private set; } = CharacterMotorState.Airborne;

        public bool IsGrounded { get; private set; }

        /// <summary>True while sprinting (standing, moving forward with sprint held, not aim-walking or <see cref="SprintBlocked"/>).</summary>
        public bool IsSprinting { get; private set; }

        /// <summary>Forces walk speed and blocks sprinting - set while aiming down sights.</summary>
        public bool AimWalk { get; set; }

        /// <summary>Blocks sprinting (ending any sprint) without changing gait otherwise - set while firing.</summary>
        public bool SprintBlocked { get; set; }

        /// <summary>
        /// True while the player is asking to sprint: sprint held, moving forward, and sprint has been
        /// pressed again since the last crouch (crouching cancels a held sprint until it's re-pressed).
        /// </summary>
        public bool SprintRequested => _input.SprintHeld && !_sprintNeedsRepress && _input.Move.y > 0f;

        private bool WantsSprint => SprintRequested && !AimWalk && !SprintBlocked;

        private bool _sprintNeedsRepress;

        /// <summary>True while the player is giving movement input.</summary>
        public bool HasMoveInput => _input.Move.sqrMagnitude > 0f;

        /// <summary>World-space horizontal velocity the motor is applying.</summary>
        public Vector3 PlanarVelocity => _planarVelocity;

        /// <summary><see cref="PlanarVelocity"/> in <see cref="MoveOrienter"/>'s yaw frame: x = right, y = forward.</summary>
        public Vector2 LocalPlanarVelocity
        {
            get
            {
                Vector3 local = Quaternion.Inverse(OrienterYaw) * _planarVelocity;
                return new Vector2(local.x, local.z);
            }
        }

        /// <summary>The full speed of the current gait (walk, run, sprint or crouch).</summary>
        public float GaitSpeed => State switch
        {
            CharacterMotorState.Crouching => crouchSpeed,
            _ when IsSprinting => sprintSpeed,
            _ when AimWalk => walkSpeed,
            _ => runSpeed,
        };

        public Transform MoveOrienter => moveOrienter;

        /// <summary>Raised with the new value whenever <see cref="IsGrounded"/> changes.</summary>
        public event Action<bool> GroundedChanged;

        /// <summary>Raised with (previous, next) on every state change.</summary>
        public event Action<CharacterMotorState, CharacterMotorState> StateChanged;

        private Quaternion OrienterYaw =>
            Quaternion.Euler(0f, moveOrienter != null ? moveOrienter.eulerAngles.y : transform.eulerAngles.y, 0f);

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            _input = CharacterInputSource.Find(this);
            _standingColliderHeight = _controller.height;
        }

        private void Update()
        {
            CheckGround();

            if (!_input.SprintHeld)
                _sprintNeedsRepress = false;

            switch (State)
            {
                case CharacterMotorState.Standing: TickStanding(); break;
                case CharacterMotorState.Crouching: TickCrouching(); break;
                case CharacterMotorState.Rolling: TickRolling(); break;
                case CharacterMotorState.Airborne: TickAirborne(); break;
            }

            TickColliderResize();
        }

        private void TickStanding()
        {
            Vector2 move = _input.Move;

            IsSprinting = WantsSprint;
            UpdatePlanarVelocity(move, GaitSpeed);

            if (_input.JumpPressed)
            {
                Jump();
                return;
            }

            if (_input.CrouchPressed)
            {
                SetState(IsSprinting ? CharacterMotorState.Rolling : CharacterMotorState.Crouching);
                return;
            }

            Move(_planarVelocity + _edgeSlipVelocity + Vector3.up * _verticalSpeed);
        }

        private void TickCrouching()
        {
            Vector2 move = _input.Move;
            UpdatePlanarVelocity(move, crouchSpeed);

            // Crouch toggles off on crouch, jump or sprint - as long as there's room to stand.
            bool wantsSprint = WantsSprint;
            if ((_input.CrouchPressed || _input.JumpPressed || wantsSprint) && HasHeadroomToStand())
            {
                if (_input.JumpPressed)
                {
                    Jump();
                    return;
                }

                SetState(CharacterMotorState.Standing);
                IsSprinting = wantsSprint;
                return;
            }

            Move(_planarVelocity + _edgeSlipVelocity + Vector3.up * _verticalSpeed);
        }

        private void TickRolling()
        {
            _rollTime += Time.deltaTime;
            float t = rollDuration > 0f ? _rollTime / rollDuration : 1f;
            _planarVelocity = Vector3.Lerp(_rollStartVelocity, Vector3.zero, t);

            Move(_planarVelocity + Vector3.up * _verticalSpeed);

            if (t >= 1f)
                SetState(CharacterMotorState.Crouching);
        }

        private void TickAirborne()
        {
            _verticalSpeed += gravity * Time.deltaTime;
            Move(_planarVelocity + Vector3.up * _verticalSpeed);

            if (IsGrounded)
                SetState(CharacterMotorState.Standing);
        }

        private void UpdatePlanarVelocity(Vector2 move, float targetSpeed)
        {
            bool slipping = _edgeSlipVelocity.sqrMagnitude > 0f;
            float target = move.sqrMagnitude == 0f || slipping ? 0f : targetSpeed;

            // Ease toward the target, snapping the last 0.1 m/s so it actually arrives.
            _currentSpeed = Mathf.Abs(_currentSpeed - target) > 0.1f
                ? Mathf.Lerp(_currentSpeed, target, Time.deltaTime * acceleration)
                : target;

            Vector3 wish = OrienterYaw * new Vector3(move.x, 0f, move.y);
            _planarVelocity = Vector3.ClampMagnitude(wish * _currentSpeed, _currentSpeed);
        }

        private void Move(Vector3 velocity) => _controller.Move(velocity * Time.deltaTime);

        private void Jump()
        {
            _verticalSpeed = Mathf.Sqrt(jumpHeight * -2f * gravity);
            SetState(CharacterMotorState.Airborne);
        }

        private void SetState(CharacterMotorState next)
        {
            CharacterMotorState previous = State;
            if (previous == next)
                return;

            // Exit
            if (previous == CharacterMotorState.Standing)
                IsSprinting = false;
            if (previous == CharacterMotorState.Airborne)
                _verticalSpeed = groundedStickSpeed;

            State = next;

            // Enter
            switch (next)
            {
                case CharacterMotorState.Standing:
                    // Carry momentum through landings and stand-ups (the kit reset to a standstill).
                    _currentSpeed = _planarVelocity.magnitude;
                    break;

                case CharacterMotorState.Rolling:
                    _rollStartVelocity = _planarVelocity;
                    _rollTime = 0f;
                    if (_rollStartVelocity == Vector3.zero)
                    {
                        StateChanged?.Invoke(previous, next);
                        SetState(CharacterMotorState.Crouching);
                        return;
                    }
                    break;
            }

            bool reduced = next == CharacterMotorState.Crouching || next == CharacterMotorState.Rolling;
            if (reduced && _input.SprintHeld)
                _sprintNeedsRepress = true; // crouching cancels sprint until the button is pressed again
            BeginColliderResize(reduced ? crouchColliderHeight : _standingColliderHeight);

            StateChanged?.Invoke(previous, next);
        }

        private void CheckGround()
        {
            bool grounded = false;
            Vector3 center = transform.position + _controller.center;

            if (_verticalSpeed <= 0f &&
                Physics.SphereCast(center, _controller.radius + _controller.skinWidth, Vector3.down, out RaycastHit hit,
                    groundCheckDistance, groundMask, QueryTriggerInteraction.Ignore))
            {
                grounded = true;

                // Standing on a ledge with the contact well off-centre and nothing directly below: slide off it.
                Vector3 feetCenter = transform.position + new Vector3(_controller.center.x, 0f, _controller.center.z);
                Vector3 contactOffset = hit.point - feetCenter;

                if (_controller.velocity.y < 0f && contactOffset.magnitude > noSlipDistance &&
                    !Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, 0.3f, groundMask, QueryTriggerInteraction.Ignore))
                {
                    Vector3 away = transform.position - hit.point;
                    away.y = 0f;
                    _edgeSlipVelocity += away * (Time.deltaTime * edgeSlipForce);
                }
                else
                {
                    _edgeSlipVelocity = Vector3.zero;
                }
            }
            else
            {
                _edgeSlipVelocity = Vector3.zero;
            }

            if (grounded == IsGrounded)
                return;

            IsGrounded = grounded;
            if (!grounded && State != CharacterMotorState.Airborne)
                SetState(CharacterMotorState.Airborne);

            GroundedChanged?.Invoke(grounded);
        }

        private bool HasHeadroomToStand()
        {
            float castDistance = _standingColliderHeight - _controller.radius + _controller.skinWidth;
            return !Physics.SphereCast(transform.position, _controller.radius, Vector3.up, out _, castDistance, groundMask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// Changes the collider's standing height, radius and crouch height (e.g. from a body
        /// profile), taking effect straight away in whatever state the character is in.
        /// </summary>
        public void SetColliderSize(float standingHeight, float radius, float crouchHeight)
        {
            if (_controller == null)
                _controller = GetComponent<CharacterController>();

            _standingColliderHeight = Mathf.Max(radius * 2f, standingHeight);
            crouchColliderHeight = Mathf.Max(radius * 2f, crouchHeight);
            _controller.radius = radius;

            bool reduced = State == CharacterMotorState.Crouching || State == CharacterMotorState.Rolling;
            float height = reduced ? crouchColliderHeight : _standingColliderHeight;
            _colliderResizeT = 1f;
            _controller.height = height;
            _controller.center = new Vector3(_controller.center.x, height / 2f, _controller.center.z);
        }

        private void BeginColliderResize(float targetHeight)
        {
            _colliderFromHeight = _controller.height;
            _colliderToHeight = targetHeight;
            _colliderResizeT = 0f;
        }

        private void TickColliderResize()
        {
            if (_colliderResizeT >= 1f)
                return;

            _colliderResizeT = colliderResizeTime > 0f
                ? Mathf.Min(1f, _colliderResizeT + Time.deltaTime / colliderResizeTime)
                : 1f;

            float height = Mathf.Lerp(_colliderFromHeight, _colliderToHeight, _colliderResizeT);
            _controller.height = height;
            _controller.center = new Vector3(_controller.center.x, height / 2f, _controller.center.z);
        }
    }
}
