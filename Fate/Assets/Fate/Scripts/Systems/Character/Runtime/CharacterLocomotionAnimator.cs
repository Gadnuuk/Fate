using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Drives the character Animator's locomotion parameters from <see cref="CharacterMotor"/>'s
    /// state: the x/y blend-tree inputs and the walk / sprint / crouch / roll / isGrounded bools.
    ///
    /// Unlike the FPS/TPS kit (which fed raw stick input into x/y, so legs snapped to a full stride
    /// while the body was still accelerating), x/y here are the motor's actual velocity divided by
    /// the current gait's full speed - legs ramp up and down with the movement.
    /// </summary>
    [DefaultExecutionOrder(50)] // after the motor has moved this frame
    public class CharacterLocomotionAnimator : MonoBehaviour
    {
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterMotor motor;

        [Tooltip("Smoothing time for the x/y blend inputs, in seconds. 0 = none.")]
        [SerializeField] private float blendDampTime = 0.1f;

        [Header("Parameter names")]
        [SerializeField] private string moveXParameter = "x";
        [SerializeField] private string moveYParameter = "y";
        [SerializeField] private string walkParameter = "walk";
        [SerializeField] private string sprintParameter = "sprint";
        [SerializeField] private string crouchParameter = "crouch";
        [SerializeField] private string rollParameter = "roll";
        [SerializeField] private string groundedParameter = "isGrounded";

        private int _moveX, _moveY, _walk, _sprint, _crouch, _roll, _grounded;

        private void Awake()
        {
            _moveX = Animator.StringToHash(moveXParameter);
            _moveY = Animator.StringToHash(moveYParameter);
            _walk = Animator.StringToHash(walkParameter);
            _sprint = Animator.StringToHash(sprintParameter);
            _crouch = Animator.StringToHash(crouchParameter);
            _roll = Animator.StringToHash(rollParameter);
            _grounded = Animator.StringToHash(groundedParameter);
        }

        private void Update()
        {
            if (animator == null || motor == null)
                return;

            CharacterMotorState state = motor.State;

            float gait = motor.GaitSpeed;
            Vector2 blend = gait > 0f ? Vector2.ClampMagnitude(motor.LocalPlanarVelocity / gait, 1f) : Vector2.zero;

            // Airborne/rolling clips don't blend on x/y; hold the last values so landing doesn't pop.
            if (state != CharacterMotorState.Airborne && state != CharacterMotorState.Rolling)
            {
                animator.SetFloat(_moveX, blend.x, blendDampTime, Time.deltaTime);
                animator.SetFloat(_moveY, blend.y, blendDampTime, Time.deltaTime);
            }

            animator.SetBool(_grounded, motor.IsGrounded);
            animator.SetBool(_walk, motor.AimWalk && state == CharacterMotorState.Standing);
            animator.SetBool(_sprint, motor.IsSprinting);
            animator.SetBool(_crouch, state == CharacterMotorState.Crouching);
            animator.SetBool(_roll, state == CharacterMotorState.Rolling);
        }
    }
}
