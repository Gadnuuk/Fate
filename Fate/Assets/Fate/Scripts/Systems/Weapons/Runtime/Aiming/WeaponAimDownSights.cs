using System;
using System.Collections.Generic;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>How the aim input enters and leaves aim-down-sights.</summary>
    public enum AimInputMode
    {
        /// <summary>Press to aim, press again to stop (the kit's behaviour).</summary>
        Toggle,

        /// <summary>Aim while the button is held.</summary>
        Hold,
    }

    /// <summary>
    /// Aim-down-sights: enters/leaves aiming from input, picks which of the held weapon's sights
    /// to look through and cycles between them, and tells the camera
    /// (<see cref="CharacterViewModes"/>), movement (<see cref="CharacterMotor.AimWalk"/>) and the
    /// weapon pose (<see cref="WeaponAimAlignment"/>) what to do.
    ///
    /// Ported from the FPS/TPS kit's WeaponSight_hangler, with: hold-to-aim option; sprinting can
    /// cancel aiming; the chosen sight is remembered per weapon; scope cameras render only while
    /// you're looking through them; on other players' copies aiming and the sight come from
    /// <see cref="WeaponNetworkSync"/>.
    /// </summary>
    public class WeaponAimDownSights : MonoBehaviour
    {
        [SerializeField] private CharacterViewModes viewModes;
        [SerializeField] private CharacterMotor motor;
        [SerializeField] private WeaponAimAlignment alignment;
        [SerializeField] private WeaponSwitcher switcher;

        [Header("Behaviour")]
        [SerializeField] private AimInputMode inputMode = AimInputMode.Toggle;

        [Tooltip("Sprinting while aiming drops out of aim (otherwise aiming just blocks sprint).")]
        [SerializeField] private bool sprintCancelsAim = true;

        [Tooltip("Remember which sight was used on each weapon (otherwise every swap starts on the first sight).")]
        [SerializeField] private bool rememberSightPerWeapon = true;

        private ICharacterInput _input;
        private readonly Dictionary<WeaponInstance, int> _sightByWeapon = new();
        private IReadOnlyList<WeaponSightPoint> _sights = Array.Empty<WeaponSightPoint>();
        private WeaponInstance _weapon;
        private int _sightIndex;
        private bool _ready;
        private bool _externalAimRequested;

        public bool IsAiming { get; private set; }

        /// <summary>Index of the sight in use on the held weapon.</summary>
        public int SightIndex => _sightIndex;

        /// <summary>When true, input is ignored and aiming is set from outside (other players' copies).</summary>
        public bool DrivenExternally { get; set; }

        /// <summary>While true, aiming can't start (e.g. during a reload). Doesn't end aiming by itself.</summary>
        public bool AimBlocked { get; set; }

        /// <summary>The sight being looked through, or null when not aiming.</summary>
        public WeaponSightPoint ActiveSight => IsAiming && _sightIndex < _sights.Count ? _sights[_sightIndex] : null;

        /// <summary>Raised with the new value whenever <see cref="IsAiming"/> changes.</summary>
        public event Action<bool> AimingChanged;

        /// <summary>Raised when the sight in use changes.</summary>
        public event Action<int> SightChanged;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
        }

        private void OnEnable()
        {
            if (switcher == null)
                return;
            switcher.SwitchStarted += HandleSwitchStarted;
            switcher.SwitchFinished += HandleSwitchFinished;
        }

        private void OnDisable()
        {
            if (switcher != null)
            {
                switcher.SwitchStarted -= HandleSwitchStarted;
                switcher.SwitchFinished -= HandleSwitchFinished;
            }

            SetAiming(false);
        }

        private void Update()
        {
            if (DrivenExternally)
                return;

            switch (inputMode)
            {
                case AimInputMode.Toggle:
                    if (_input.AimPressed)
                        SetAiming(!IsAiming);
                    break;

                case AimInputMode.Hold:
                    if (_input.AimHeld != IsAiming)
                        SetAiming(_input.AimHeld);
                    break;
            }

            // Ask the motor so a sprint held through a crouch (which needs a re-press) doesn't drop aim.
            bool wantsSprint = motor != null ? motor.SprintRequested : _input.SprintHeld && _input.Move.y > 0f;
            if (IsAiming && sprintCancelsAim && wantsSprint)
                SetAiming(false);

            if (IsAiming && _input.SightCyclePressed)
                SetSight(_sightIndex + 1);
        }

        /// <summary>Starts or stops aiming. Ignored while switching weapons or with no sight to aim through.</summary>
        public void SetAiming(bool aiming)
        {
            if (DrivenExternally)
                _externalAimRequested = aiming;

            if (aiming && (!_ready || _sights.Count == 0 || (AimBlocked && !DrivenExternally)))
                aiming = false;

            if (aiming == IsAiming)
                return;

            IsAiming = aiming;

            if (viewModes != null)
                viewModes.SetAiming(aiming);
            if (motor != null)
                motor.AimWalk = aiming;

            ApplySight();
            AimingChanged?.Invoke(aiming);
        }

        /// <summary>Uses the held weapon's sight at <paramref name="index"/> (wraps around).</summary>
        public void SetSight(int index)
        {
            if (_sights.Count == 0)
                return;

            int next = ((index % _sights.Count) + _sights.Count) % _sights.Count;
            if (next == _sightIndex)
                return;

            SetScope(_sightIndex, false);
            _sightIndex = next;
            if (rememberSightPerWeapon && _weapon != null)
                _sightByWeapon[_weapon] = _sightIndex;

            ApplySight();
            SightChanged?.Invoke(_sightIndex);
        }

        private void HandleSwitchStarted()
        {
            bool requested = _externalAimRequested;
            SetAiming(false);
            _externalAimRequested = requested;

            _ready = false;
            for (int i = 0; i < _sights.Count; i++)
                SetScope(i, false);
            _sights = Array.Empty<WeaponSightPoint>();
            _weapon = null;
        }

        private void HandleSwitchFinished(CarriedWeapon weapon)
        {
            _ready = true;
            _weapon = weapon?.Instance;
            _sights = weapon != null && weapon.Model != null ? weapon.Model.Sights : Array.Empty<WeaponSightPoint>();
            _sightIndex = rememberSightPerWeapon && _weapon != null && _sightByWeapon.TryGetValue(_weapon, out int saved) && saved < _sights.Count ? saved : 0;

            for (int i = 0; i < _sights.Count; i++)
                SetScope(i, false);

            // Another player who was aiming before their swap finished: aim again now there's a sight.
            if (DrivenExternally && _externalAimRequested)
                SetAiming(true);
        }

        private void ApplySight()
        {
            WeaponSightPoint sight = _sightIndex < _sights.Count ? _sights[_sightIndex] : null;
            SetScope(_sightIndex, IsAiming);

            if (alignment != null)
                alignment.SetAiming(IsAiming, sight);
        }

        private void SetScope(int index, bool live)
        {
            if (index >= 0 && index < _sights.Count && _sights[index] != null)
                _sights[index].SetLive(live);
        }
    }
}
