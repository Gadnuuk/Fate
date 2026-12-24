using System;
using Fate.Systems.Character;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fate.Systems.Weapons
{
    /// <summary>What a shot hit. Damage is reported, not applied - that's the game design layer.</summary>
    public struct WeaponHit
    {
        public CarriedWeapon Weapon;
        public Collider Collider;
        public Vector3 Point;
        public Vector3 Normal;
        public Vector3 Direction;
        public float Distance;
        public float Damage;

        /// <summary>True if a character was hit (collider tagged with the hit-box tag).</summary>
        public bool IsCharacter;
    }

    /// <summary>Where one shot's pellets ended - enough for other players to show it.</summary>
    public struct ShotData
    {
        public Vector3[] Points;
        public Vector3[] Normals;

        /// <summary>Per pellet: 0 = missed, 1 = hit the world, 2 = hit a character.</summary>
        public byte[] Surfaces;
    }

    /// <summary>
    /// Fires the weapon in hand: single / automatic / burst, at the weapon's rate, with spread
    /// (tighter while aiming down sights). Every shot is hitscan - each pellet is an instant ray
    /// from the camera - and the shooter's machine decides what it hit. Hits push rigidbodies and
    /// are reported through <see cref="Hit"/>; nothing takes damage here.
    ///
    /// Replaces the FPS/TPS kit's Weapon.Shoot (which spawned physics bullets that hit nothing for
    /// anyone else) and the fire part of Input_Handler.
    /// </summary>
    public class WeaponFiring : MonoBehaviour
    {
        private const byte Missed = 0, HitWorld = 1, HitCharacter = 2;

        [SerializeField] private WeaponSwitcher switcher;
        [SerializeField] private WeaponAimDownSights aimDownSights;

        [Tooltip("Optional. While this lowers the weapon against a wall, it can't fire.")]
        [SerializeField] private WeaponCollision wallCollision;

        [Tooltip("Optional. Can't fire while reloading.")]
        [SerializeField] private WeaponReload reload;

        [Header("Aim")]
        [Tooltip("The camera the player sees through - shots go down its centre.")]
        [SerializeField] private Transform aimCamera;

        [Tooltip("Shots start level with this point (the character's head), not at the camera, so things between a third-person camera and the character aren't hit.")]
        [SerializeField] private Transform aimStartDepth;

        [SerializeField] private LayerMask hitMask = ~0;

        [Tooltip("Colliders with this tag count as characters (flesh impacts, IsCharacter).")]
        [SerializeField] private string characterTag = "HitBox";

        [Header("Sprint")]
        [Tooltip("Optional (found on the character if empty). Firing stops sprinting and blocks it while shooting.")]
        [SerializeField] private CharacterMotor motor;

        [Tooltip("Seconds after the last shot before sprinting can start again.")]
        [SerializeField] private float sprintRecoveryTime = 0.35f;

        private ICharacterInput _input;
        private float _sprintBlockedUntil;
        private Transform _self;
        private float _nextShotTime;
        private int _burstRemaining;
        private bool _dryFireLatched;

        /// <summary>When true, input is ignored - shots arrive from the network (other players' copies).</summary>
        public bool DrivenExternally { get; set; }

        /// <summary>Raised for every shot fired, locally or from the network (recoil listens).</summary>
        public event Action<CarriedWeapon> Fired;

        /// <summary>Raised for each pellet that hits something, on the shooter's machine only.</summary>
        public event Action<WeaponHit> Hit;

        /// <summary>Raised after a local shot with what other players need to show it.</summary>
        public event Action<ShotData> ShotFired;

        /// <summary>Raised when the trigger is pulled on an empty magazine (once per pull; reload listens).</summary>
        public event Action<CarriedWeapon> DryFired;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
            var character = GetComponentInParent<CharacterController>();
            _self = character != null ? character.transform : transform.root;
            if (motor == null)
                motor = _self.GetComponentInChildren<CharacterMotor>(true);
        }

        private void OnDisable()
        {
            if (motor != null)
                motor.SprintBlocked = false;
        }

        private void Update()
        {
            if (DrivenExternally || switcher == null)
                return;

            TickTrigger();

            if (motor != null)
                motor.SprintBlocked = Time.time < _sprintBlockedUntil || _burstRemaining > 0;
        }

        private void TickTrigger()
        {
            if (!_input.FireHeld)
                _dryFireLatched = false;

            CarriedWeapon weapon = switcher.Current;
            bool canFire = weapon != null
                && !switcher.IsSwitching
                && !(wallCollision != null && wallCollision.IsLowered)
                && !(reload != null && reload.IsReloading);
            if (!canFire)
            {
                _burstRemaining = 0;
                return;
            }

            WeaponStats stats = weapon.Stats;
            bool ready = Time.time >= _nextShotTime;

            // Empty: one click per trigger pull - including holding the trigger through the last round.
            if (weapon.Instance.UsesAmmo && weapon.Instance.Rounds <= 0)
            {
                _burstRemaining = 0;
                if (ready && _input.FireHeld && !_dryFireLatched)
                {
                    _dryFireLatched = true;
                    weapon.Model?.PlaySound(weapon.Archetype.Sound(WeaponSoundSlot.DryFire));
                    DryFired?.Invoke(weapon);
                }

                return;
            }

            switch (stats.fireMode)
            {
                case WeaponFireMode.Single:
                    if (ready && _input.FirePressed)
                        Fire(weapon);
                    break;

                case WeaponFireMode.Automatic:
                    if (_input.FireHeld)
                    {
                        // Keep sprint blocked between shots, however slow the weapon fires.
                        BlockSprint();
                        if (ready)
                            Fire(weapon);
                    }
                    break;

                case WeaponFireMode.Burst:
                    if (_burstRemaining == 0 && ready && _input.FirePressed)
                        _burstRemaining = Mathf.Max(1, stats.burstCount);
                    if (_burstRemaining > 0 && ready)
                    {
                        _burstRemaining--;
                        Fire(weapon);
                    }
                    break;
            }
        }

        private void BlockSprint() => _sprintBlockedUntil = Time.time + sprintRecoveryTime;

        private void Fire(CarriedWeapon weapon)
        {
            BlockSprint();
            WeaponStats stats = weapon.Stats;
            _nextShotTime = Time.time + Mathf.Max(0.01f, stats.fireInterval);

            if (weapon.Instance.UsesAmmo)
                weapon.Instance.Rounds -= Mathf.Max(1, stats.ammoPerShot);

            Ray aim = AimRay();
            float spread = stats.spread * (aimDownSights != null && aimDownSights.IsAiming ? stats.aimedSpreadMultiplier : 1f);
            int pellets = Mathf.Max(1, stats.pellets);

            var shot = new ShotData
            {
                Points = new Vector3[pellets],
                Normals = new Vector3[pellets],
                Surfaces = new byte[pellets],
            };

            for (int i = 0; i < pellets; i++)
            {
                Vector3 direction = Spread(aim.direction, spread);
                var ray = new Ray(aim.origin, direction);

                if (CharacterPhysics.Raycast(_self, ray, stats.range, hitMask, out RaycastHit hit))
                {
                    bool character = !string.IsNullOrEmpty(characterTag) && hit.collider.CompareTag(characterTag);
                    shot.Points[i] = hit.point;
                    shot.Normals[i] = hit.normal;
                    shot.Surfaces[i] = character ? HitCharacter : HitWorld;

                    if (hit.rigidbody != null)
                        hit.rigidbody.AddForceAtPosition(direction * stats.impactForce, hit.point);

                    Hit?.Invoke(new WeaponHit
                    {
                        Weapon = weapon,
                        Collider = hit.collider,
                        Point = hit.point,
                        Normal = hit.normal,
                        Direction = direction,
                        Distance = hit.distance,
                        Damage = stats.damage,
                        IsCharacter = character,
                    });
                }
                else
                {
                    shot.Points[i] = ray.GetPoint(Mathf.Min(stats.range, 200f));
                    shot.Surfaces[i] = Missed;
                }
            }

            PlayShot(weapon, shot);
            ShotFired?.Invoke(shot);
        }

        /// <summary>Shows a shot another player fired (no hits are decided here).</summary>
        public void PlayRemoteShot(ShotData shot)
        {
            CarriedWeapon weapon = switcher != null ? switcher.Current : null;
            if (weapon != null && shot.Points != null)
                PlayShot(weapon, shot);
        }

        private void PlayShot(CarriedWeapon weapon, ShotData shot)
        {
            WeaponArchetype archetype = weapon.Archetype;
            WeaponModel model = weapon.Model;
            Transform muzzle = model != null ? model.Muzzle : transform;

            WeaponVfx muzzleFlash = archetype.Vfx(WeaponVfxSlot.MuzzleFlash);
            if (muzzleFlash != null)
                muzzleFlash.Spawn(muzzle.position, muzzle.rotation);

            WeaponVfx casingVfx = archetype.Vfx(WeaponVfxSlot.Casing);
            WeaponVfx tracerVfx = archetype.Vfx(WeaponVfxSlot.Tracer);
            WeaponVfx surfaceImpact = archetype.Vfx(WeaponVfxSlot.SurfaceImpact);
            WeaponVfx fleshImpact = archetype.Vfx(WeaponVfxSlot.FleshImpact);

            if (model != null)
            {
                model.PlaySound(archetype.Sound(WeaponSoundSlot.Fire));

                model.CycleBolt();

                Transform port = model.CasingPort;
                if (port != null && casingVfx != null)
                {
                    GameObject casing = casingVfx.Spawn(port.position, Random.rotation);
                    if (casing != null && casing.TryGetComponent(out Rigidbody body))
                        body.AddForce(port.forward * 55f + new Vector3(Random.Range(-20, 40), Random.Range(-20, 40), Random.Range(-20, 40)));
                }
            }

            for (int i = 0; i < shot.Points.Length; i++)
            {
                if (tracerVfx != null)
                {
                    GameObject tracer = tracerVfx.Spawn(muzzle.position, Quaternion.identity);
                    if (tracer != null && tracer.TryGetComponent(out WeaponTracer streak))
                        streak.Show(muzzle.position, shot.Points[i]);
                }

                if (shot.Surfaces[i] == Missed)
                    continue;

                bool character = shot.Surfaces[i] == HitCharacter;
                WeaponVfx impact = character ? fleshImpact : surfaceImpact;
                Vector3 normal = shot.Normals[i];
                if (impact != null)
                    impact.Spawn(shot.Points[i] + normal * 0.001f, Quaternion.FromToRotation(Vector3.up, normal));
            }

            Fired?.Invoke(weapon);
        }

        private Ray AimRay()
        {
            Transform cam = aimCamera != null ? aimCamera : transform;
            Vector3 origin = cam.position;
            Vector3 forward = cam.forward;

            // Start level with the character's head so a third-person camera's ray can't hit
            // things behind the character.
            if (aimStartDepth != null)
            {
                float depth = Vector3.Dot(aimStartDepth.position - origin, forward);
                if (depth > 0f)
                    origin += forward * depth;
            }

            return new Ray(origin, forward);
        }

        private static Vector3 Spread(Vector3 direction, float coneDegrees)
        {
            if (coneDegrees <= 0f)
                return direction;

            // Uniform-ish within the cone: random tilt up to the cone angle, random roll around the aim.
            Vector3 perpendicular = Vector3.Cross(direction, Vector3.up);
            if (perpendicular.sqrMagnitude < 1e-6f)
                perpendicular = Vector3.Cross(direction, Vector3.right);

            Quaternion tilt = Quaternion.AngleAxis(Random.Range(0f, coneDegrees), perpendicular.normalized);
            Quaternion roll = Quaternion.AngleAxis(Random.Range(0f, 360f), direction);
            return roll * tilt * direction;
        }
    }
}
