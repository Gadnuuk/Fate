using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Turns the character's body to face where they're looking. While moving (or rolling /
    /// airborne) the body follows the view yaw closely (eased at <see cref="followRate"/>). While standing still the view can swing
    /// up to <see cref="deadZoneAngle"/> either side freely (spine aim covers the difference); past
    /// that the body trails at the edge of the dead zone and then turns in place to catch up,
    /// playing a turn clip on <see cref="turnLayer"/> when standing.
    ///
    /// Ported from the FPS/TPS kit's BodyTurnHandler; it now reads <see cref="CharacterMotor"/>
    /// instead of being poked by each move state.
    /// </summary>
    [DefaultExecutionOrder(60)] // after the motor and look have updated this frame
    public class CharacterBodyYaw : MonoBehaviour
    {
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterMotor motor;

        [Tooltip("Transform whose yaw is the view direction - normally the look pivot.")]
        [SerializeField] private Transform viewOrienter;

        [Tooltip("The transform rotated to face the view.")]
        [SerializeField] private Transform body;

        [Tooltip("Seconds a turn-in-place takes.")]
        [SerializeField] private float turnTime = 0.5f;

        [Tooltip("Degrees the view may swing either side of the body before it turns in place.")]
        [SerializeField] private float deadZoneAngle = 45f;

        [Tooltip("While moving: how quickly the body catches up with the view. Higher = tighter; very high snaps (the old behaviour).")]
        [SerializeField] private float followRate = 15f;

        [Header("Turn-in-place animation")]
        [SerializeField] private int turnLayer = 2;
        [SerializeField] private string turnLeftState = "Turn_Left";
        [SerializeField] private string turnRightState = "Turn_Right";

        private bool _turning;
        private bool _turnLeft;
        private float _turnElapsed;
        private float _turnStartYaw;

        private void Update()
        {
            if (motor == null || viewOrienter == null || body == null)
                return;

            float viewYaw = viewOrienter.eulerAngles.y;

            if (ShouldFollowView())
            {
                // Ease in rather than snapping: starting to move with the view up to the dead zone
                // away from the body (or mid turn-in-place) used to pop the body round in one frame.
                _turning = false;
                float next = Mathf.LerpAngle(body.eulerAngles.y, viewYaw, 1f - Mathf.Exp(-followRate * Time.deltaTime));
                float lag = Mathf.DeltaAngle(viewYaw, next);
                if (Mathf.Abs(lag) > deadZoneAngle)
                    next = viewYaw + Mathf.Sign(lag) * deadZoneAngle;
                SetBodyYaw(next);
                return;
            }

            float delta = Mathf.DeltaAngle(body.eulerAngles.y, viewYaw);
            if (Mathf.Abs(delta) > deadZoneAngle)
            {
                // Hold the body at the edge of the dead zone, then turn in place toward the view.
                SetBodyYaw(viewYaw - Mathf.Sign(delta) * deadZoneAngle);
                StartTurn(delta < 0f);
            }

            if (!_turning)
                return;

            _turnElapsed += Time.deltaTime;
            float t = turnTime > 0f ? Mathf.Clamp01(_turnElapsed / turnTime) : 1f;
            SetBodyYaw(Mathf.LerpAngle(_turnStartYaw, viewYaw, t));

            if (t >= 1f)
                _turning = false;
        }

        private bool ShouldFollowView()
        {
            switch (motor.State)
            {
                case CharacterMotorState.Standing:
                case CharacterMotorState.Crouching:
                    return motor.HasMoveInput;
                default:
                    return true;
            }
        }

        private void StartTurn(bool left)
        {
            // Keep a turn clip that's already playing the same way instead of restarting it every
            // frame of a long swing (the kit restarted it, freezing the clip on its first frame).
            bool replayClip = !_turning || _turnLeft != left;

            _turning = true;
            _turnLeft = left;
            _turnElapsed = 0f;
            _turnStartYaw = body.eulerAngles.y;

            if (replayClip && animator != null && motor.State == CharacterMotorState.Standing)
                animator.Play(left ? turnLeftState : turnRightState, turnLayer, 0f);
        }

        private void SetBodyYaw(float yaw) => body.rotation = Quaternion.Euler(0f, yaw, 0f);
    }
}
