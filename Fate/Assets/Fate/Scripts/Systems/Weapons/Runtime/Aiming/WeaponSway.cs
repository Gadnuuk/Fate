using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Weapon pose layer: the weapon lags behind fast turns and settles back - it turns by look
    /// input x the held weapon's sway strength, eased at its sway smoothing.
    /// Ported from the FPS/TPS kit's ViewingResistance (+ the rotation constraint that copied it
    /// onto the weapon).
    /// </summary>
    public class WeaponSway : MonoBehaviour, IWeaponPoseLayer
    {
        [SerializeField] private WeaponSwitcher switcher;

        [Tooltip("Multiplies every weapon's sway strength.")]
        [SerializeField] private float strengthScale = 1f;

        private ICharacterInput _input;
        private Quaternion _sway = Quaternion.identity;

        /// <summary>Current sway angle in degrees (for diagnostics).</summary>
        public float SwayDegrees => Quaternion.Angle(Quaternion.identity, _sway);

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            CarriedWeapon weapon = switcher != null ? switcher.Current : null;
            float strength = weapon != null ? weapon.Stats.swayStrength * strengthScale : 0f;
            float smoothing = weapon != null ? weapon.Stats.swaySmoothing : 5f;

            // Mouse look can read well past 1 on a flick - keep the sway bounded.
            Vector2 look = Vector2.ClampMagnitude(_input.Look, 1f);
            Quaternion target = Quaternion.Euler(-look.y * strength, look.x * strength, 0f);

            _sway = Quaternion.Slerp(_sway, target, 1f - Mathf.Exp(-smoothing * deltaTime));
            rotation *= _sway;
        }
    }
}
