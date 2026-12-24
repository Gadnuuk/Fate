using System;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>Where a reload is, for the reload animation (<see cref="WeaponReloadPose"/>).</summary>
    public enum WeaponReloadStage
    {
        None,

        /// <summary>Whole-magazine reload. Refills at the weapon's commit point.</summary>
        Magazine,

        /// <summary>One at a time: getting into the reload.</summary>
        Entering,

        /// <summary>One at a time: loading a round (repeats per round).</summary>
        LoadingRound,

        /// <summary>One at a time: getting out of the reload.</summary>
        Exiting,
    }

    /// <summary>
    /// Reloads the weapon in hand. Starts on the reload button or (optionally) when the trigger is
    /// pulled on an empty magazine. A whole-magazine reload refills at the weapon's commit point;
    /// one-at-a-time weapons (shotguns) load a round per cycle and can fire between rounds.
    /// Rounds come from <see cref="Reserve"/> - infinite until the game design layer supplies one.
    ///
    /// Cancelled by: switching weapons, sprinting, and firing while rounds are left (each can be
    /// turned off). Starting a reload drops aim-down-sights and blocks it until the reload ends.
    ///
    /// On other players' copies the reload only plays (from <see cref="WeaponNetworkSync"/>) and
    /// never touches ammo - the owner decides ammo, like hits.
    ///
    /// New for Fate - the FPS/TPS kit had no reload or ammo.
    /// </summary>
    [DefaultExecutionOrder(-5)] // before WeaponFiring, so a fire press can cancel the reload and shoot the same frame
    public class WeaponReload : MonoBehaviour
    {
        [SerializeField] private WeaponSwitcher switcher;
        [SerializeField] private WeaponFiring firing;
        [SerializeField] private WeaponAimDownSights aimDownSights;
        [SerializeField] private CharacterMotor motor;

        [Header("Behaviour")]
        [Tooltip("Pulling the trigger on an empty magazine starts a reload.")]
        [SerializeField] private bool autoReloadOnEmpty = true;

        [SerializeField] private bool sprintCancels = true;

        [Tooltip("Pulling the trigger with rounds in the magazine cancels the reload and fires.")]
        [SerializeField] private bool fireCancels = true;

        private ICharacterInput _input;
        private CarriedWeapon _weapon;
        private float _stageTime;
        private float _stageDuration;
        private bool _committed;
        private bool _remoteStopRequested;
        private IWeaponAmmoReserve _reserve;

        /// <summary>Where reloads take rounds from. Set by the game design layer; infinite until then.</summary>
        public IWeaponAmmoReserve Reserve
        {
            get => _reserve ?? InfiniteAmmoReserve.Instance;
            set => _reserve = value;
        }

        /// <summary>When true, input is ignored and reloads come from the network (other players' copies).</summary>
        public bool DrivenExternally { get; set; }

        public bool IsReloading => Stage != WeaponReloadStage.None;
        public WeaponReloadStage Stage { get; private set; }

        /// <summary>0..1 through the current <see cref="Stage"/>.</summary>
        public float StageProgress => _stageDuration > 0f ? Mathf.Clamp01(_stageTime / _stageDuration) : 1f;

        /// <summary>The weapon being reloaded.</summary>
        public CarriedWeapon Weapon => IsReloading ? _weapon : null;

        /// <summary>For network sync: 0 = not reloading, 1 = magazine (rounds left), 2 = magazine (empty), 3 = one at a time.</summary>
        public byte NetworkState { get; private set; }

        public event Action<CarriedWeapon> ReloadStarted;

        /// <summary>Raised when a reload completes (magazine full, or one-at-a-time loading finished).</summary>
        public event Action<CarriedWeapon> ReloadFinished;

        /// <summary>Raised when a reload is interrupted. Rounds already loaded stay loaded.</summary>
        public event Action<CarriedWeapon> ReloadCancelled;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
        }

        private void OnEnable()
        {
            if (switcher != null)
                switcher.SwitchStarted += HandleSwitchStarted;
            if (firing != null)
                firing.DryFired += HandleDryFired;
        }

        private void OnDisable()
        {
            if (switcher != null)
                switcher.SwitchStarted -= HandleSwitchStarted;
            if (firing != null)
                firing.DryFired -= HandleDryFired;
            Cancel();
        }

        private void Update()
        {
            if (!DrivenExternally)
                ReadInput();

            if (IsReloading)
                Advance(Time.deltaTime);
        }

        private void ReadInput()
        {
            if (!IsReloading)
            {
                if (_input.ReloadPressed)
                    TryStart();
                return;
            }

            if (_weapon != CurrentWeapon)
            {
                Cancel();
                return;
            }

            if (sprintCancels && motor != null && motor.IsSprinting)
            {
                Cancel();
                return;
            }

            // Firing cancels while there's something to fire.
            bool fireInput = _input.FirePressed || (_input.FireHeld && _weapon.Stats.fireMode == WeaponFireMode.Automatic);
            if (fireCancels && fireInput && _weapon.Instance.Rounds > 0)
                Cancel();
        }

        /// <summary>Starts reloading the weapon in hand, if it can be: it uses ammo, has room, the reserve has rounds and nothing's in the way.</summary>
        public bool TryStart()
        {
            if (IsReloading || DrivenExternally)
                return false;

            CarriedWeapon weapon = CurrentWeapon;
            if (weapon == null || !weapon.Instance.CanTakeRounds)
                return false;
            if (switcher.IsSwitching)
                return false;
            if (motor != null && motor.IsSprinting)
                return false;
            if (Reserve.Available(weapon.Instance) <= 0)
                return false;

            WeaponStats stats = weapon.Stats;
            bool empty = weapon.Instance.Rounds == 0;
            NetworkState = stats.loadOneAtATime ? (byte)3 : empty ? (byte)2 : (byte)1;
            Begin(weapon);
            return true;
        }

        /// <summary>Stops the reload. Rounds already loaded stay loaded.</summary>
        public void Cancel()
        {
            if (!IsReloading)
                return;

            CarriedWeapon weapon = _weapon;
            End();
            ReloadCancelled?.Invoke(weapon);
        }

        /// <summary>
        /// Other players' copies: shows the owner's reload. <paramref name="state"/> is the owner's
        /// <see cref="NetworkState"/>; 0 stops it.
        /// </summary>
        public void ApplyRemote(byte state)
        {
            if (!DrivenExternally)
                return;

            if (state == 0)
            {
                if (!IsReloading)
                    return;
                // A one-at-a-time reload finishes its round and steps out. A magazine reload stopped
                // before the refill was cancelled; past it, it's (nearly) done - let it play out.
                if (Stage is WeaponReloadStage.Entering or WeaponReloadStage.LoadingRound)
                    _remoteStopRequested = true;
                else if (Stage == WeaponReloadStage.Magazine && StageProgress < _weapon.Stats.reloadCommitPoint)
                    Cancel();
                return;
            }

            if (IsReloading || CurrentWeapon == null)
                return;

            NetworkState = state;
            Begin(CurrentWeapon);
        }

        private void Begin(CarriedWeapon weapon)
        {
            _weapon = weapon;
            _committed = false;
            _remoteStopRequested = false;

            WeaponStats stats = weapon.Stats;
            if (NetworkState == 3)
                SetStage(WeaponReloadStage.Entering, stats.reloadTime * 0.5f);
            else
                SetStage(WeaponReloadStage.Magazine, NetworkState == 2 ? stats.reloadTime : stats.tacticalReloadTime);

            if (!DrivenExternally && aimDownSights != null)
            {
                aimDownSights.SetAiming(false);
                aimDownSights.AimBlocked = true;
            }

            weapon.Model?.PlaySound(weapon.Archetype.Sound(WeaponSoundSlot.ReloadStart));
            ReloadStarted?.Invoke(weapon);
        }

        private void Advance(float deltaTime)
        {
            _stageTime += deltaTime;
            WeaponStats stats = _weapon.Stats;
            WeaponSoundCue loadSound = _weapon.Archetype.Sound(WeaponSoundSlot.ReloadLoad);

            switch (Stage)
            {
                case WeaponReloadStage.Magazine:
                    if (!_committed && StageProgress >= stats.reloadCommitPoint)
                    {
                        _committed = true;
                        LoadRounds(_weapon.Stats.magazineSize);
                        _weapon.Model?.PlaySound(loadSound);
                    }

                    if (_stageTime >= _stageDuration)
                        Finish();
                    break;

                case WeaponReloadStage.Entering:
                    if (_stageTime >= _stageDuration)
                        NextRoundOrExit();
                    break;

                case WeaponReloadStage.LoadingRound:
                    if (!_committed && StageProgress >= stats.reloadCommitPoint)
                    {
                        _committed = true;
                        LoadRounds(1);
                        _weapon.Model?.PlaySound(loadSound);
                    }

                    if (_stageTime >= _stageDuration)
                        NextRoundOrExit();
                    break;

                case WeaponReloadStage.Exiting:
                    if (_stageTime >= _stageDuration)
                        Finish();
                    break;
            }
        }

        private void NextRoundOrExit()
        {
            bool more = DrivenExternally
                ? !_remoteStopRequested
                : _weapon.Instance.CanTakeRounds && Reserve.Available(_weapon.Instance) > 0;

            _committed = false;
            if (more)
                SetStage(WeaponReloadStage.LoadingRound, _weapon.Stats.roundLoadTime);
            else
                SetStage(WeaponReloadStage.Exiting, _weapon.Stats.reloadTime * 0.5f);
        }

        private void LoadRounds(int wanted)
        {
            // Other players' copies only show the reload.
            if (DrivenExternally)
                return;

            WeaponInstance instance = _weapon.Instance;
            int room = instance.Stats.magazineSize - instance.Rounds;
            int given = Reserve.Take(instance, Mathf.Min(wanted, room));
            instance.Rounds += Mathf.Max(0, given);
        }

        private void Finish()
        {
            CarriedWeapon weapon = _weapon;
            weapon.Model?.PlaySound(weapon.Archetype.Sound(WeaponSoundSlot.ReloadEnd));
            End();
            ReloadFinished?.Invoke(weapon);
        }

        private void End()
        {
            Stage = WeaponReloadStage.None;
            NetworkState = 0;
            _stageTime = 0f;
            _stageDuration = 0f;
            _weapon = null;
            _remoteStopRequested = false;

            if (aimDownSights != null && !DrivenExternally)
                aimDownSights.AimBlocked = false;
        }

        private void SetStage(WeaponReloadStage stage, float duration)
        {
            Stage = stage;
            _stageTime = 0f;
            _stageDuration = Mathf.Max(0.01f, duration);
        }

        private CarriedWeapon CurrentWeapon => switcher != null && !switcher.IsSwitching ? switcher.Current : null;

        private void HandleSwitchStarted() => Cancel();

        private void HandleDryFired(CarriedWeapon weapon)
        {
            if (autoReloadOnEmpty && !DrivenExternally)
                TryStart();
        }
    }
}
