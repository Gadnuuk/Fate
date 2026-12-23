using System.Collections;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Recoil, as a weapon pose layer: each shot kicks the view (through
    /// <see cref="CharacterLook.AddRecoil"/>, which eases it in and recovers) and plays the weapon
    /// model's position/rotation kick from the weapon's <see cref="WeaponRecoilProfile"/> curves.
    ///
    /// Ported from the FPS/TPS kit's RecoilController, with these changes: it no longer forces
    /// <see cref="Time.timeScale"/> to 1 every frame (which broke pausing); camera recoil recovers
    /// instead of permanently walking the aim; the model kick is a pose layer instead of writing
    /// proxy objects that constraint rigs copied onto the weapon.
    /// </summary>
    public class WeaponRecoil : MonoBehaviour, IWeaponPoseLayer
    {
        private const int CurveIntegrationSteps = 32;

        [SerializeField] private CharacterLook look;

        [Tooltip("Scales every camera kick. 1 = the weapon's authored strength.")]
        [SerializeField] private float cameraKickScale = 1f;

        [Tooltip("Scales the weapon model's kick. 1 = the weapon's authored strength.")]
        [SerializeField] private float modelKickScale = 1f;

        [SerializeField] private WeaponFiring firing;

        private Coroutine _rotationRoutine;
        private Coroutine _positionRoutine;
        private Vector3 _kickEuler;
        private Vector3 _kickPosition;

        private void OnEnable()
        {
            if (firing != null)
                firing.Fired += HandleShot;
        }

        private void OnDisable()
        {
            if (firing != null)
                firing.Fired -= HandleShot;
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            position += _kickPosition * modelKickScale;
            rotation *= Quaternion.Euler(_kickEuler * modelKickScale);
        }

        private void HandleShot(CarriedWeapon weapon)
        {
            WeaponRecoilProfile model = weapon?.Stats.recoil;
            if (model == null)
                return;

            KickCamera(model);

            if (_rotationRoutine != null) StopCoroutine(_rotationRoutine);
            if (_positionRoutine != null) StopCoroutine(_positionRoutine);

            if (model.modelRotation.Length > 0)
                _rotationRoutine = StartCoroutine(PlayKick(model, model.modelRotation, rotate: true));
            if (model.modelPosition.Length > 0)
                _positionRoutine = StartCoroutine(PlayKick(model, model.modelPosition, rotate: false));
        }

        private void KickCamera(WeaponRecoilProfile model)
        {
            WeaponRecoilProfile.Axis[] axes = model.camera;
            if (look == null || axes.Length == 0)
                return;

            // The kit added value * curve(t) every frame for a second, i.e. value * the curve's
            // area. Hand that total to the look, which does its own easing and recovery.
            Vector3 values = RollAxisValues(model, axes);
            float pitch = values.x * CurveArea(axes[0].curve);
            float yaw = axes.Length > 1 ? values.y * CurveArea(axes[1].curve) : 0f;

            look.AddRecoil(new Vector2(pitch, yaw) * cameraKickScale);
        }

        private IEnumerator PlayKick(WeaponRecoilProfile model, WeaponRecoilProfile.Axis[] axes, bool rotate)
        {
            Vector3 values = RollAxisValues(model, axes);

            for (float t = 0f; t < 1f; t += Time.deltaTime)
            {
                Vector3 kick = new(
                    values.x * Evaluate(axes, 0, t),
                    values.y * Evaluate(axes, 1, t),
                    values.z * Evaluate(axes, 2, t));

                // Per axis: for the first smoothReturnTime seconds, blend from where the previous
                // shot's kick had got to into this shot's curve; after that, follow the curve.
                if (rotate)
                    _kickEuler = BlendFromLast(_kickEuler, kick, axes, t);
                else
                    _kickPosition = BlendFromLast(_kickPosition, kick, axes, t);

                yield return null;
            }
        }

        private static Vector3 BlendFromLast(Vector3 last, Vector3 kick, WeaponRecoilProfile.Axis[] axes, float t) =>
            new(BlendAxis(last.x, kick.x, axes, 0, t), BlendAxis(last.y, kick.y, axes, 1, t), BlendAxis(last.z, kick.z, axes, 2, t));

        private static float BlendAxis(float last, float kick, WeaponRecoilProfile.Axis[] axes, int axis, float t)
        {
            if (axis >= axes.Length)
                return 0f;

            float returnTime = axes[axis].smoothReturnTime;
            return returnTime > 0f && t / returnTime < 1f ? Mathf.Lerp(last, kick, t / returnTime) : kick;
        }

        private static float Evaluate(WeaponRecoilProfile.Axis[] axes, int axis, float t) =>
            axis < axes.Length ? axes[axis].curve.Evaluate(t) : 0f;

        private static Vector3 RollAxisValues(WeaponRecoilProfile model, WeaponRecoilProfile.Axis[] axes) =>
            new(RollAxis(model, axes, 0), RollAxis(model, axes, 1), RollAxis(model, axes, 2));

        private static float RollAxis(WeaponRecoilProfile model, WeaponRecoilProfile.Axis[] axes, int axis)
        {
            if (axis >= axes.Length)
                return 0f;

            WeaponRecoilProfile.Axis a = axes[axis];
            float force = model.force * a.share;
            return a.randomValue ? Random.Range(a.canBeNegative ? -force : 0f, force) : force;
        }

        private static float CurveArea(AnimationCurve curve)
        {
            if (curve == null)
                return 0f;

            float area = 0f;
            const float step = 1f / CurveIntegrationSteps;
            for (int i = 0; i < CurveIntegrationSteps; i++)
                area += curve.Evaluate((i + 0.5f) * step) * step;
            return area;
        }
    }
}
