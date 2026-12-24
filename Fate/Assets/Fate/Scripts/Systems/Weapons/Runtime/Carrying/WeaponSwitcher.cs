using System;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Which carried weapon is in hand, and the animated switch between them: put the current
    /// weapon away with its mount's put-away clip, then draw the next with its mount's draw clip.
    /// The <see cref="WeaponSwitchState"/>s on those clips drive the hand IK, the mount-to-hand
    /// blend and the grips through this component.
    ///
    /// Requests made mid-switch are queued (the kit dropped them). Replaces the FPS/TPS kit's
    /// WeaponController switching + GunChange_SMB sequencing + EventsCenter.
    /// </summary>
    public class WeaponSwitcher : MonoBehaviour
    {
        [SerializeField] private Animator animator;
        [SerializeField] private WeaponCarrier carrier;
        [SerializeField] private CharacterWeaponMounts mounts;

        [SerializeField] private CharacterHandIK rightHandIK;
        [SerializeField] private CharacterHandIK leftHandIK;

        [Tooltip("Animator layer the switch clips are on.")]
        [SerializeField] private int weaponLayer = 1;

        [SerializeField] private float crossFadeTime = 0.25f;

        [Tooltip("State played to bring the first weapon straight into the hands on spawn.")]
        [SerializeField] private string spawnDrawState = "GunPickUp";

        [Tooltip("Float parameter the switch states use as their speed multiplier - set from each weapon's switch speed.")]
        [SerializeField] private string switchSpeedParameter = "WeaponSwitchSpeed";

        private int _switchSpeedHash;
        private bool _hasSwitchSpeed;

        private CarriedWeapon _pending;
        private bool _hasQueued;
        private CarriedWeapon _queued;

        /// <summary>The weapon in (or coming into) the hands, or null.</summary>
        public CarriedWeapon Current { get; private set; }

        /// <summary>True from the start of a switch until the new weapon is fully drawn.</summary>
        public bool IsSwitching { get; private set; }

        /// <summary>When true, switches come from the network (other players' copies).</summary>
        public bool DrivenExternally { get; set; }

        /// <summary>Raised when a switch starts (the held weapon can no longer fire or aim).</summary>
        public event Action SwitchStarted;

        /// <summary>Raised when the new <see cref="Current"/> is ready to use.</summary>
        public event Action<CarriedWeapon> SwitchFinished;

        /// <summary>Raised whenever a switch to a weapon is requested and accepted (for network sync).</summary>
        public event Action<CarriedWeapon> EquipRequested;

        private void Awake()
        {
            _switchSpeedHash = Animator.StringToHash(switchSpeedParameter);
            if (animator != null)
            {
                foreach (AnimatorControllerParameter parameter in animator.parameters)
                {
                    if (parameter.nameHash == _switchSpeedHash && parameter.type == AnimatorControllerParameterType.Float)
                        _hasSwitchSpeed = true;
                }
            }
        }

        /// <summary>Plays the switch states at <paramref name="weapon"/>'s switch speed.</summary>
        private void SetSwitchSpeed(CarriedWeapon weapon)
        {
            if (_hasSwitchSpeed && weapon != null)
                animator.SetFloat(_switchSpeedHash, Mathf.Max(0.05f, weapon.Stats.switchSpeed));
        }

        private void OnEnable()
        {
            if (carrier != null)
                carrier.Changed += HandleCarriedChanged;
        }

        private void OnDisable()
        {
            if (carrier != null)
                carrier.Changed -= HandleCarriedChanged;
        }

        /// <summary>Switches to <paramref name="weapon"/>, which must be carried. Queued if a switch is already running.</summary>
        public void Equip(CarriedWeapon weapon)
        {
            if (weapon == null || carrier == null || !Contains(weapon))
                return;

            if (IsSwitching)
            {
                _hasQueued = true;
                _queued = weapon;
                return;
            }

            if (weapon == Current)
                return;

            EquipRequested?.Invoke(weapon);
            BeginSwitch();

            if (Current == null)
            {
                // Nothing in hand: draw straight away.
                Current = weapon;
                PlayDraw(weapon, spawn: !_drewOnce);
                return;
            }

            string putAway = MountFor(Current)?.PutAwayState;
            if (string.IsNullOrEmpty(putAway))
            {
                // No put-away clip for this mount: snap the old weapon away and draw.
                Current.InHand = 0f;
                Current = weapon;
                PlayDraw(weapon, spawn: false);
                return;
            }

            _pending = weapon;
            SetSwitchSpeed(Current);
            animator.CrossFadeInFixedTime(putAway, crossFadeTime, weaponLayer);
        }

        /// <summary>Switches to the next carried weapon after the current one, wrapping around.</summary>
        public void EquipNext(int direction = 1)
        {
            int count = carrier != null ? carrier.Carried.Count : 0;
            if (count == 0)
                return;

            CarriedWeapon from = IsSwitching && _hasQueued ? _queued : (_pending ?? Current);
            int index = from != null ? IndexOf(from) : -1;
            int next = ((index + direction) % count + count) % count;
            Equip(carrier.Carried[next]);
        }

        private bool _drewOnce;

        private void PlayDraw(CarriedWeapon weapon, bool spawn)
        {
            _drewOnce = true;
            string state = spawn ? spawnDrawState : MountFor(weapon)?.DrawState;
            if (string.IsNullOrEmpty(state))
                state = spawnDrawState;
            SetSwitchSpeed(weapon);
            animator.CrossFadeInFixedTime(state, crossFadeTime, weaponLayer);
        }

        /// <summary>The mount whose clips move this weapon: its own, else its class's first choice.</summary>
        private static WeaponMount MountFor(CarriedWeapon weapon)
        {
            if (weapon.Mount != null)
                return weapon.Mount;
            WeaponMount[] preferred = weapon.Archetype.Class != null ? weapon.Archetype.Class.PreferredMounts : null;
            return preferred != null && preferred.Length > 0 ? preferred[0] : null;
        }

        private void HandleCarriedChanged()
        {
            // The held weapon was taken away: empty hands.
            if (Current != null && !Contains(Current))
            {
                Current = null;
                SetHandWeights(0f, 0f);
            }

            if (_pending != null && !Contains(_pending))
                _pending = null;
            if (_hasQueued && !Contains(_queued))
                _hasQueued = false;

            // First weapon given (spawn, or after being empty-handed): draw it.
            if (Current == null && !IsSwitching && !DrivenExternally && carrier.Carried.Count > 0)
                Equip(carrier.Carried[0]);
        }

        // --- Called by WeaponSwitchState -------------------------------------------------------

        // Also flagged by states marked "begins switch" (e.g. the spawn draw), in case one is played directly.
        internal void OnSwitchStateBegan() => BeginSwitch();

        private void BeginSwitch()
        {
            if (IsSwitching)
                return;
            IsSwitching = true;
            SwitchStarted?.Invoke();
        }

        internal void OnPutAwayFinished(int layer)
        {
            if (_pending == null)
                return;

            Current = _pending;
            _pending = null;
            PlayDraw(Current, spawn: false);
        }

        internal void OnSwitchStateEnded()
        {
            if (!IsSwitching || _pending != null)
                return;

            IsSwitching = false;
            SwitchFinished?.Invoke(Current);

            if (_hasQueued)
            {
                _hasQueued = false;
                Equip(_queued);
            }
        }

        private float _inHandOffsetBlend;
        private bool _offsetBaseCaptured;
        private Quaternion _offsetBaseRotation = Quaternion.identity;

        /// <summary>Re-applies the held weapon's in-hand offset and rotation (e.g. after it was tuned), blended in by the draw.</summary>
        public void RefreshInHandOffset()
        {
            Transform point = mounts != null ? mounts.InHandOffsetPoint : null;
            if (point == null)
                return;

            // The point's own authored turn, kept under the weapon's.
            if (!_offsetBaseCaptured)
            {
                _offsetBaseCaptured = true;
                _offsetBaseRotation = point.localRotation;
            }

            WeaponArchetype archetype = Current != null ? Current.Archetype : null;
            point.localPosition = archetype != null ? archetype.InHandOffset * _inHandOffsetBlend : Vector3.zero;
            Quaternion turn = archetype != null ? Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(archetype.InHandRotation), _inHandOffsetBlend) : Quaternion.identity;
            point.localRotation = turn * _offsetBaseRotation;
        }

        internal void SetChannel(WeaponSwitchChannel channel, float value)
        {
            switch (channel)
            {
                case WeaponSwitchChannel.RightHandIK:
                    if (rightHandIK != null) rightHandIK.Weight = value;
                    break;
                case WeaponSwitchChannel.LeftHandIK:
                    if (leftHandIK != null) leftHandIK.Weight = value;
                    break;
                case WeaponSwitchChannel.InHand:
                    if (Current != null) Current.InHand = Mathf.Clamp01(value);
                    break;
                case WeaponSwitchChannel.HeldInLeftHand:
                    if (Current != null) Current.HeldInLeftHand = Mathf.Clamp01(value);
                    break;
                case WeaponSwitchChannel.InHandOffset:
                    _inHandOffsetBlend = value;
                    RefreshInHandOffset();
                    break;
            }
        }

        internal void SetGrip(WeaponHand hand, WeaponGrip grip)
        {
            CharacterHandIK ik = hand == WeaponHand.Right ? rightHandIK : leftHandIK;
            if (ik != null)
                ik.Target = Current != null && Current.Model != null ? Current.Model.GetGrip(grip) : null;
        }

        private void SetHandWeights(float right, float left)
        {
            if (rightHandIK != null) rightHandIK.Weight = right;
            if (leftHandIK != null) leftHandIK.Weight = left;
        }

        private bool Contains(CarriedWeapon weapon) => IndexOf(weapon) >= 0;

        private int IndexOf(CarriedWeapon weapon)
        {
            for (int i = 0; i < carrier.Carried.Count; i++)
            {
                if (carrier.Carried[i] == weapon)
                    return i;
            }

            return -1;
        }
    }
}
