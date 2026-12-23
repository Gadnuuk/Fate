using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// The character's view direction: turns look input into yaw/pitch, clamps pitch, and layers
    /// a recoil offset on top that springs back on its own. Writes the result to
    /// <see cref="lookPivot"/> (which the third-person / aim cameras follow and the movement, body
    /// and aim systems read) and exposes it as <see cref="ViewRotation"/> for the first-person
    /// camera (see <see cref="CharacterLookPovExtension"/>).
    ///
    /// Ported from the FPS/TPS kit's CameraController (+ the look part of Input_Handler), with
    /// these changes: the view starts facing the way the character spawned instead of world
    /// forward; recoil is a separate offset that recovers instead of permanently moving the aim.
    /// </summary>
    [DefaultExecutionOrder(-10)] // before the motor and body read the view this frame
    public class CharacterLook : MonoBehaviour
    {
        [Tooltip("Rotated to the view direction every frame.")]
        [SerializeField] private Transform lookPivot;

        [Tooltip("Degrees per second of turn at full look-axis deflection (mouse or right stick).")]
        [SerializeField] private float sensitivity = 150f;

        [Tooltip("How far up or down the view can pitch, in degrees.")]
        [SerializeField] private float pitchLimit = 80f;

        [Header("Recoil")]
        [Tooltip("How quickly the view follows a recoil kick. Higher = snappier.")]
        [SerializeField] private float recoilSnappiness = 25f;

        [Tooltip("How quickly the recoil offset returns to zero, in degrees per second.")]
        [SerializeField] private float recoilRecoverySpeed = 12f;

        [Tooltip("Share of every kick that stays in the aim permanently (0 = full recovery, 1 = none, like the kit).")]
        [Range(0f, 1f)]
        [SerializeField] private float recoilRetained = 0f;

        private ICharacterInput _input;
        private float _pitch;
        private float _yaw;
        private Vector2 _recoilTarget;
        private Vector2 _recoil;

        /// <summary>Base pitch in degrees (positive = down), without recoil.</summary>
        public float Pitch => _pitch;

        /// <summary>Base yaw in degrees, without recoil.</summary>
        public float Yaw => _yaw;

        /// <summary>The final view rotation including recoil.</summary>
        public Quaternion ViewRotation => Quaternion.Euler(_pitch + _recoil.x, _yaw + _recoil.y, 0f);

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
            var character = GetComponentInParent<CharacterController>();
            _yaw = (character != null ? character.transform : transform).eulerAngles.y;
        }

        /// <summary>Snaps the view to a direction, e.g. on respawn. Clears any recoil.</summary>
        public void SetView(float pitch, float yaw)
        {
            _pitch = Mathf.Clamp(pitch, -pitchLimit, pitchLimit);
            _yaw = yaw;
            _recoil = _recoilTarget = Vector2.zero;
            Apply();
        }

        /// <summary>
        /// Kicks the view by (pitch, yaw) degrees - negative pitch is up. The kick eases in and then
        /// recovers, except for the <see cref="recoilRetained"/> share, which is added to the aim.
        /// </summary>
        public void AddRecoil(Vector2 kick)
        {
            Vector2 retained = kick * recoilRetained;
            _pitch = Mathf.Clamp(_pitch + retained.x, -pitchLimit, pitchLimit);
            _yaw += retained.y;
            _recoilTarget += kick - retained;
        }

        private void Update()
        {
            Vector2 look = _input.Look;
            _yaw += look.x * sensitivity * Time.deltaTime;
            _pitch = Mathf.Clamp(_pitch - look.y * sensitivity * Time.deltaTime, -pitchLimit, pitchLimit);

            _recoilTarget = Vector2.MoveTowards(_recoilTarget, Vector2.zero, recoilRecoverySpeed * Time.deltaTime);
            _recoil = Vector2.Lerp(_recoil, _recoilTarget, 1f - Mathf.Exp(-recoilSnappiness * Time.deltaTime));

            Apply();
        }

        private void Apply()
        {
            if (lookPivot != null)
                lookPivot.rotation = ViewRotation;
        }
    }
}
