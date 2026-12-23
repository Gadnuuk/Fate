using System.Collections.Generic;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Procedural reload animation, so every weapon reloads without hand-made clips:
    /// <list type="bullet">
    /// <item>as a weapon pose layer, it tilts and lowers the weapon for the reload;</item>
    /// <item>as a hand target driver, it walks the left hand through the reload - to the magazine,
    /// pulls it down and out of sight, to the "pouch" for a new one, back up into the weapon and
    /// back to the foregrip (or, loading one at a time, pouch → magazine/port per round).</item>
    /// </list>
    /// The magazine is the weapon model's <see cref="WeaponModel.Magazine"/>; without one the hand
    /// just goes through the motions. Follows <see cref="WeaponReload"/>, so it plays the same on
    /// other players' copies. A per-class clip can replace it later.
    /// </summary>
    public class WeaponReloadPose : MonoBehaviour, IWeaponPoseLayer, ICharacterHandTargets
    {
        [SerializeField] private WeaponReload reload;

        [Tooltip("The left hand's IK - pointed at this component's own target during a reload.")]
        [SerializeField] private CharacterHandIK leftHandIK;

        [Header("Weapon pose")]
        [Tooltip("Weapon rotation at full reload pose (pitch, yaw, roll in degrees, around the grip).")]
        [SerializeField] private Vector3 tilt = new(-10f, -15f, 35f);

        [Tooltip("Weapon offset at full reload pose (metres, in the weapon's space).")]
        [SerializeField] private Vector3 offset = new(0.02f, -0.06f, -0.03f);

        [Tooltip("How quickly the weapon settles back if a reload is cancelled.")]
        [SerializeField] private float cancelBlendSpeed = 12f;

        [Header("Hand path (weapon space)")]
        [Tooltip("How far the magazine is pulled out, along the weapon's down.")]
        [SerializeField] private float magazineDrop = 0.2f;

        [Tooltip("Where the hand goes to fetch a new magazine/round, from the magazine's rest point.")]
        [SerializeField] private Vector3 pouchOffset = new(-0.05f, -0.3f, -0.2f);

        private readonly Dictionary<Transform, Vector3> _magazineRest = new();

        private Transform _handTarget;
        private Transform _originalTarget;
        private bool _overriding;
        private float _weight;
        private float _handBlend;
        private Vector3 _lastHandLocal;
        private WeaponModel _model;

        private void Awake()
        {
            _handTarget = new GameObject("ReloadLeftHandTarget").transform;
            _handTarget.SetParent(transform, false);
        }

        private void OnDisable()
        {
            RestoreMagazine();
            ReleaseHand();
            _weight = 0f;
            _handBlend = 0f;
        }

        // --- Weapon pose --------------------------------------------------------------------------

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            float target = PoseWeight();
            _weight = reload != null && reload.IsReloading
                ? target
                : Mathf.MoveTowards(_weight, 0f, cancelBlendSpeed * deltaTime);

            if (_weight <= 0f)
                return;

            float w = Smooth(_weight);
            position += rotation * (offset * w);
            rotation *= Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(tilt), w);
        }

        /// <summary>0..1 how far into the reload pose the weapon is, from the reload's timeline.</summary>
        private float PoseWeight()
        {
            if (reload == null)
                return 0f;

            float p = reload.StageProgress;
            return reload.Stage switch
            {
                WeaponReloadStage.Magazine => Mathf.Min(Ramp(p, 0f, 0.12f), 1f - Ramp(p, 0.88f, 1f)),
                WeaponReloadStage.Entering => p,
                WeaponReloadStage.LoadingRound => 1f,
                WeaponReloadStage.Exiting => 1f - p,
                _ => 0f,
            };
        }

        // --- Left hand + magazine -----------------------------------------------------------------

        public void UpdateHandTargets(float deltaTime)
        {
            if (leftHandIK == null)
                return;

            bool reloading = reload != null && reload.IsReloading;
            WeaponModel model = reloading && reload.Weapon != null ? reload.Weapon.Model : _model;

            if (model != _model)
            {
                RestoreMagazine();
                _model = model;
            }

            if (_model == null)
            {
                ReleaseHand();
                return;
            }

            // Whatever the switcher set (normally the foregrip) is where the hand comes from and goes back to.
            if (leftHandIK.Target != _handTarget)
                _originalTarget = leftHandIK.Target;
            Transform grip = _originalTarget;
            if (grip == null)
            {
                ReleaseHand();
                return;
            }

            Transform modelTransform = _model.transform;
            Transform magazine = _model.Magazine;
            Vector3 magazineRestLocal = MagazineRestInModel(magazine, grip);

            if (reloading)
            {
                _handBlend = 1f;
                _lastHandLocal = HandPath(magazineRestLocal, modelTransform.InverseTransformPoint(grip.position), out Vector3 magazineLocal, out bool magazineVisible);
                PlaceMagazine(magazine, magazineLocal, magazineVisible);
            }
            else
            {
                RestoreMagazine();
                _handBlend = Mathf.MoveTowards(_handBlend, 0f, cancelBlendSpeed * deltaTime);
            }

            if (_handBlend <= 0f)
            {
                ReleaseHand();
                return;
            }

            Vector3 path = modelTransform.TransformPoint(_lastHandLocal);
            _handTarget.SetPositionAndRotation(Vector3.Lerp(grip.position, path, Smooth(_handBlend)), grip.rotation);
            leftHandIK.Target = _handTarget;
            _overriding = true;
        }

        /// <summary>
        /// Where the hand is in the reload (model space), and where the magazine is. Times are
        /// fractions of the stage.
        /// </summary>
        private Vector3 HandPath(Vector3 magazineRest, Vector3 grip, out Vector3 magazine, out bool magazineVisible)
        {
            float p = reload.StageProgress;
            Vector3 down = Vector3.down * magazineDrop;
            Vector3 pouch = magazineRest + pouchOffset;
            magazine = magazineRest;
            magazineVisible = true;

            switch (reload.Stage)
            {
                case WeaponReloadStage.Magazine:
                    // to the magazine → pull it down → it's gone, hand to the pouch → wait →
                    // new magazine up into the weapon (refill happens about here) → back to the grip.
                    if (p < 0.15f) return Vector3.Lerp(grip, magazineRest, Ramp(p, 0f, 0.15f));
                    if (p < 0.35f)
                    {
                        magazine = Vector3.Lerp(magazineRest, magazineRest + down, Ramp(p, 0.15f, 0.35f));
                        return magazine;
                    }

                    if (p < 0.55f)
                    {
                        magazineVisible = false;
                        return Vector3.Lerp(magazineRest + down, pouch, Ramp(p, 0.35f, 0.45f));
                    }

                    if (p < 0.75f)
                    {
                        float t = Ramp(p, 0.55f, 0.75f);
                        magazine = t < 0.5f
                            ? Vector3.Lerp(pouch, magazineRest + down, t * 2f)
                            : Vector3.Lerp(magazineRest + down, magazineRest, t * 2f - 1f);
                        return magazine;
                    }

                    return Vector3.Lerp(magazineRest, grip, Ramp(p, 0.75f, 0.9f));

                case WeaponReloadStage.LoadingRound:
                    // grip → pouch → push a round in at the magazine/port → back.
                    if (p < 0.35f) return Vector3.Lerp(grip, pouch, Ramp(p, 0f, 0.35f));
                    if (p < 0.7f) return Vector3.Lerp(pouch, magazineRest, Ramp(p, 0.35f, 0.6f));
                    return Vector3.Lerp(magazineRest, grip, Ramp(p, 0.7f, 1f));

                default:
                    return grip;
            }
        }

        /// <summary>The magazine's resting point in model space - or, without one, a little below the foregrip.</summary>
        private Vector3 MagazineRestInModel(Transform magazine, Transform grip)
        {
            Transform model = _model.transform;
            if (magazine == null)
                return model.InverseTransformPoint(grip.position) + new Vector3(0f, -0.08f, -0.1f);

            if (!_magazineRest.TryGetValue(magazine, out Vector3 restLocal))
            {
                restLocal = magazine.localPosition;
                _magazineRest[magazine] = restLocal;
            }

            Vector3 world = magazine.parent != null ? magazine.parent.TransformPoint(restLocal) : restLocal;
            return model.InverseTransformPoint(world);
        }

        private void PlaceMagazine(Transform magazine, Vector3 modelLocal, bool visible)
        {
            if (magazine == null)
                return;

            Vector3 world = _model.transform.TransformPoint(modelLocal);
            magazine.localPosition = magazine.parent != null ? magazine.parent.InverseTransformPoint(world) : world;
            if (magazine.gameObject.activeSelf != visible)
                magazine.gameObject.SetActive(visible);
        }

        private void RestoreMagazine()
        {
            Transform magazine = _model != null ? _model.Magazine : null;
            if (magazine == null || !_magazineRest.TryGetValue(magazine, out Vector3 rest))
                return;

            magazine.localPosition = rest;
            if (!magazine.gameObject.activeSelf)
                magazine.gameObject.SetActive(true);
        }

        private void ReleaseHand()
        {
            if (!_overriding)
                return;

            _overriding = false;
            if (leftHandIK != null && leftHandIK.Target == _handTarget)
                leftHandIK.Target = _originalTarget;
        }

        private static float Ramp(float value, float from, float to) => Mathf.Clamp01((value - from) / (to - from));

        private static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
