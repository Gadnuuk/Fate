using System;
using System.Collections.Generic;
using Fate.Systems.Character;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Fate.Systems.Weapons
{
    /// <summary>A stack of one grenade type a character carries.</summary>
    [Serializable]
    public class GrenadeSupply
    {
        public GrenadeArchetype archetype;
        [Min(0)] public int count = 1;
    }

    /// <summary>Everything another player's copy needs to fly the same throw.</summary>
    public struct GrenadeThrow
    {
        public int ThrowId;
        public GrenadeArchetype Archetype;
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;

        /// <summary>Fuse left at release (less than the full time if cooked).</summary>
        public float Fuse;
    }

    /// <summary>
    /// Throws grenades: hold the grenade button to ready one (the pin comes out, the arc shows,
    /// and - if the grenade can be cooked - the fuse starts), release to throw it along the aim.
    /// Hold a cooking grenade too long and it goes off in hand. The weapon in hand lowers while
    /// throwing (this is also a weapon pose layer) and can't fire. The grenade-cycle button picks
    /// which carried type is next.
    ///
    /// Like <see cref="WeaponFiring"/>, the thrower's machine decides everything - when it goes off
    /// and what the blast hit - and reports hits through <see cref="Hit"/> without applying them.
    /// <see cref="GrenadeNetworkSync"/> shows throws and detonations to other players.
    /// </summary>
    public class GrenadeThrower : MonoBehaviour, IWeaponPoseLayer
    {
        [SerializeField] private WeaponSwitcher switcher;

        [Tooltip("Disabled while throwing so the weapon can't fire.")]
        [SerializeField] private WeaponFiring firing;

        [Tooltip("Optional. Can't ready a grenade mid-reload.")]
        [SerializeField] private WeaponReload reload;

        [Header("Aim")]
        [Tooltip("The camera the player sees through - grenades go where it looks.")]
        [SerializeField] private Transform aimCamera;

        [Tooltip("The character's head. The throw starts no nearer the camera than this, so a third-person camera doesn't throw from behind the character.")]
        [SerializeField] private Transform aimStartDepth;

        [Tooltip("Optional. Where grenades leave from. Empty = the camera, offset by Release Offset.")]
        [SerializeField] private Transform throwOrigin;

        [Tooltip("Where grenades leave from relative to the camera (right, up, forward), when there's no Throw Origin.")]
        [SerializeField] private Vector3 releaseOffset = new(0.25f, -0.1f, 0.5f);

        [Tooltip("What blasts and the throw clearance check can hit.")]
        [SerializeField] private LayerMask collisionMask = ~0;

        [Tooltip("Colliders with this tag count as characters.")]
        [SerializeField] private string characterTag = "HitBox";

        [Tooltip("Optional. Shows the arc while readying.")]
        [SerializeField] private GrenadeTrajectory trajectory;

        [Header("Weapon while throwing")]
        [SerializeField] private Vector3 loweredPosition = new(0.05f, -0.25f, -0.1f);
        [SerializeField] private Vector3 loweredRotation = new(35f, -20f, 0f);
        [SerializeField] private float lowerRate = 12f;

        [Tooltip("Seconds the weapon stays down after the grenade leaves the hand.")]
        [SerializeField] private float lowerHoldAfterThrow = 0.3f;

        [Header("Carrying")]
        [Tooltip("Most grenades this character can carry, all types together.")]
        [Min(1)] [SerializeField] private int maxGrenades = 4;

        [Tooltip("Seconds after a throw before another grenade (of any type) can be readied.")]
        [Min(0f)] [SerializeField] private float throwCooldown = 0.8f;

        [Header("Placeholder until the game design layer")]
        [Tooltip("Grenades given on spawn. The game design layer (loadouts, loot) will replace this.")]
        [SerializeField] private GrenadeSupply[] startingGrenades = new GrenadeSupply[0];

        private readonly List<GrenadeSupply> _supplies = new();
        private readonly Dictionary<int, GrenadeProjectile> _live = new();

        // Other players' grenades that went off by themselves before the thrower's word came.
        private readonly HashSet<int> _wentOffEarly = new();
        private bool _applyingRemote;

        private ICharacterInput _input;
        private Transform _self;
        private CharacterController _character;
        private int _selected;
        private bool _started;
        private bool _gaveStartingGrenades;
        private bool _drivenExternally;

        private enum State { Idle, Readying, Releasing }
        private State _state;
        private GrenadeArchetype _readied;
        private float _readiedAt;
        private float _releaseAt;
        private float _cooldownUntil;
        private float _lowerUntil;
        private float _lower;
        private int _nextThrowId;

        /// <summary>When true, input is ignored and nothing is given on spawn - throws arrive from the network (other players' copies).</summary>
        public bool DrivenExternally
        {
            get => _drivenExternally;
            set
            {
                _drivenExternally = value;
                if (value)
                    CancelReady();
                else if (_started)
                    GiveStartingGrenades();
            }
        }

        public IReadOnlyList<GrenadeSupply> Supplies => _supplies;

        /// <summary>The grenade type the next throw uses, or null when carrying none.</summary>
        public GrenadeArchetype Selected => _supplies.Count > 0 ? _supplies[Mathf.Clamp(_selected, 0, _supplies.Count - 1)].archetype : null;

        /// <summary>True from readying a grenade until it leaves the hand.</summary>
        public bool IsThrowing => _state != State.Idle;

        /// <summary>Seconds of fuse left on a cooking grenade in hand, or -1.</summary>
        public float CookRemaining => _state != State.Idle && _readied != null && CanCook(_readied)
            ? Mathf.Max(0f, _readied.Stats.fuseTime - (Time.time - _readiedAt))
            : -1f;

        /// <summary>Raised when a grenade is readied (pin out).</summary>
        public event Action<GrenadeArchetype> Readied;

        /// <summary>Raised for every throw made here (the network listens).</summary>
        public event Action<GrenadeThrow> Thrown;

        /// <summary>Raised when one of this character's grenades goes off - with hits on the thrower's machine.</summary>
        public event Action<GrenadeDetonation> Detonated;

        /// <summary>Raised per target the blast reached, on the thrower's machine only.</summary>
        public event Action<GrenadeHit> Hit;

        /// <summary>Raised when supplies or the selection change.</summary>
        public event Action SuppliesChanged;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
            _character = GetComponentInParent<CharacterController>();
            _self = _character != null ? _character.transform : transform.root;
        }

        private void Start()
        {
            _started = true;
            if (!DrivenExternally)
                GiveStartingGrenades();
        }

        private void OnDisable()
        {
            CancelReady();
            SetFiringBlocked(false);
        }

        private void GiveStartingGrenades()
        {
            if (_gaveStartingGrenades || _supplies.Count > 0)
                return;

            _gaveStartingGrenades = true;
            foreach (GrenadeSupply supply in startingGrenades)
            {
                if (supply != null)
                    Add(supply.archetype, supply.count);
            }
        }

        // --- Supplies -----------------------------------------------------------------------------

        /// <summary>Most grenades this character can carry, all types together.</summary>
        public int MaxGrenades => maxGrenades;

        /// <summary>Grenades carried right now, all types together.</summary>
        public int TotalCount
        {
            get
            {
                int total = 0;
                foreach (GrenadeSupply supply in _supplies)
                    total += supply.count;
                return total;
            }
        }

        /// <summary>Adds grenades, up to the character's carry limit (all types together). Returns how many were taken.</summary>
        public int Add(GrenadeArchetype archetype, int count)
        {
            if (archetype == null || count <= 0)
                return 0;

            int room = maxGrenades - TotalCount;
            if (room <= 0)
                return 0;

            GrenadeSupply supply = _supplies.Find(s => s.archetype == archetype);
            if (supply == null)
            {
                supply = new GrenadeSupply { archetype = archetype, count = 0 };
                _supplies.Add(supply);
            }

            int taken = Mathf.Min(room, count);
            supply.count += taken;
            SuppliesChanged?.Invoke();
            return taken;
        }

        public int Count(GrenadeArchetype archetype)
        {
            GrenadeSupply supply = _supplies.Find(s => s.archetype == archetype);
            return supply?.count ?? 0;
        }

        /// <summary>Picks the next carried type that has any left.</summary>
        public void SelectNext()
        {
            if (_supplies.Count == 0 || IsThrowing)
                return;

            for (int i = 1; i <= _supplies.Count; i++)
            {
                int candidate = (_selected + i) % _supplies.Count;
                if (_supplies[candidate].count > 0)
                {
                    _selected = candidate;
                    break;
                }
            }

            SuppliesChanged?.Invoke();
        }

        private void Consume(GrenadeArchetype archetype)
        {
            GrenadeSupply supply = _supplies.Find(s => s.archetype == archetype);
            if (supply == null)
                return;

            supply.count = Mathf.Max(0, supply.count - 1);
            if (supply.count == 0 && _supplies.IndexOf(supply) == _selected)
                SelectNext();
            SuppliesChanged?.Invoke();
        }

        // --- Throwing -----------------------------------------------------------------------------

        private void Update()
        {
            if (DrivenExternally)
            {
                SetFiringBlocked(false);
                return;
            }

            switch (_state)
            {
                case State.Idle:
                    if (_input.GrenadeCyclePressed)
                        SelectNext();
                    if (_input.GrenadePressed)
                        TryReady();
                    break;

                case State.Readying:
                    UpdateReadying();
                    break;

                case State.Releasing:
                    if (Time.time >= _releaseAt)
                        Throw(cookedOff: false);
                    break;
            }

            SetFiringBlocked(_state != State.Idle);
        }

        private void TryReady()
        {
            GrenadeArchetype archetype = Selected;
            if (archetype == null || archetype.Projectile == null || Count(archetype) <= 0 || Time.time < _cooldownUntil)
                return;
            if (switcher != null && switcher.IsSwitching)
                return;
            if (reload != null && reload.IsReloading)
                return;

            _state = State.Readying;
            _readied = archetype;
            _readiedAt = Time.time;
            OneShotAudio.Play(archetype.Sound(WeaponSoundSlot.GrenadeReady), ReleasePoint(), 15f);
            Readied?.Invoke(archetype);
        }

        private void UpdateReadying()
        {
            // Cooked too long: it goes off in hand.
            if (CanCook(_readied) && Time.time - _readiedAt >= _readied.Stats.fuseTime)
            {
                Throw(cookedOff: true);
                return;
            }

            // Aiming down sights puts back a grenade whose fuse hasn't started.
            if (!CanCook(_readied) && _input.AimPressed)
            {
                CancelReady();
                return;
            }

            if (!_input.GrenadeHeld)
            {
                _state = State.Releasing;
                _releaseAt = Time.time + _readied.Stats.releaseDelay;
                if (trajectory != null)
                    trajectory.Hide();
                return;
            }

            if (trajectory != null)
            {
                Vector3 origin = ReleasePoint();
                Rigidbody body = _readied.Projectile.GetComponent<Rigidbody>();
                trajectory.Show(_self, origin, LaunchVelocity(_readied), ProjectileRadius(_readied.Projectile), body != null ? body.linearDamping : 0f, _readied.Stats.radius);
            }
        }

        private void CancelReady()
        {
            _state = State.Idle;
            _readied = null;
            if (trajectory != null)
                trajectory.Hide();
        }

        private void Throw(bool cookedOff)
        {
            GrenadeArchetype archetype = _readied;
            GrenadeStats stats = archetype.Stats;
            float fuse = CanCook(archetype) ? stats.fuseTime - (Time.time - _readiedAt) : stats.fuseTime;

            var data = new GrenadeThrow
            {
                ThrowId = ++_nextThrowId,
                Archetype = archetype,
                Position = ReleasePoint(),
                Velocity = cookedOff ? Vector3.zero : LaunchVelocity(archetype),
                AngularVelocity = Random.onUnitSphere * (stats.spin * Mathf.Deg2Rad),
                Fuse = Mathf.Max(0f, fuse),
            };

            Consume(archetype);
            CancelReady();
            _cooldownUntil = Time.time + throwCooldown;
            _lowerUntil = Time.time + lowerHoldAfterThrow;

            Spawn(data, authority: true);
            Thrown?.Invoke(data);
        }

        /// <summary>Shows a throw another player made (their copy of this character).</summary>
        public void SpawnRemote(GrenadeThrow data)
        {
            _lowerUntil = Time.time + lowerHoldAfterThrow;
            Spawn(data, authority: false);
        }

        /// <summary>The thrower's machine says grenade <paramref name="throwId"/> went off here.</summary>
        public void ApplyRemoteDetonation(int throwId, GrenadeArchetype archetype, Vector3 point, Vector3 normal)
        {
            if (_wentOffEarly.Remove(throwId))
                return;

            if (_live.TryGetValue(throwId, out GrenadeProjectile projectile) && projectile != null)
            {
                _applyingRemote = true;
                try
                {
                    projectile.Detonate(point, normal);
                }
                finally
                {
                    _applyingRemote = false;
                }

                return;
            }

            // Never saw the throw (joined late, or it already went off by itself): just show it.
            _live.Remove(throwId);
            if (archetype != null)
                GrenadeBlast.PlayEffects(archetype, point, normal, collisionMask);
        }

        private void Spawn(GrenadeThrow data, bool authority)
        {
            if (data.Archetype == null || data.Archetype.Projectile == null)
                return;

            Quaternion rotation = data.Velocity.sqrMagnitude > 0.01f ? Quaternion.LookRotation(data.Velocity) : transform.rotation;
            GrenadeProjectile projectile = Instantiate(data.Archetype.Projectile, data.Position, rotation);
            projectile.name = $"{data.Archetype.name} ({data.ThrowId})";
            projectile.Detonated += HandleDetonated;
            _live[data.ThrowId] = projectile;

            projectile.Launch(data.Archetype, data.ThrowId, _self, data.Velocity, data.AngularVelocity, data.Fuse, authority, collisionMask, characterTag);

            OneShotAudio.Play(data.Archetype.Sound(WeaponSoundSlot.GrenadeThrow), data.Position, 25f);
        }

        private void HandleDetonated(GrenadeDetonation detonation)
        {
            _live.Remove(detonation.ThrowId);
            if (!detonation.IsAuthority && !_applyingRemote)
                _wentOffEarly.Add(detonation.ThrowId);

            if (detonation.Hits != null)
            {
                foreach (GrenadeHit hit in detonation.Hits)
                    Hit?.Invoke(hit);
            }

            Detonated?.Invoke(detonation);
        }

        // --- Aim ----------------------------------------------------------------------------------

        private Vector3 LaunchVelocity(GrenadeArchetype archetype)
        {
            GrenadeStats stats = archetype.Stats;
            Transform cam = aimCamera != null ? aimCamera : transform;
            Vector3 direction = Quaternion.AngleAxis(-stats.throwAngle, cam.right) * cam.forward;
            Vector3 inherited = _character != null ? _character.velocity * stats.inheritVelocity : Vector3.zero;
            return direction * stats.throwSpeed + inherited;
        }

        /// <summary>Where the grenade leaves the hand - pulled back if that's inside a wall.</summary>
        private Vector3 ReleasePoint()
        {
            Transform cam = aimCamera != null ? aimCamera : transform;
            Vector3 point;
            if (throwOrigin != null)
            {
                point = throwOrigin.position;
            }
            else
            {
                point = cam.TransformPoint(releaseOffset);
                if (aimStartDepth != null)
                {
                    float depth = Vector3.Dot(aimStartDepth.position - cam.position, cam.forward);
                    if (depth > 0f)
                        point += cam.forward * depth;
                }
            }

            // Keep it on the near side of any wall between the head and the hand.
            Vector3 safe = aimStartDepth != null ? aimStartDepth.position : _self.position + Vector3.up * 1.5f;
            Vector3 toPoint = point - safe;
            float distance = toPoint.magnitude;
            const float radius = 0.1f;
            if (distance > 1e-3f && CharacterPhysics.SphereCast(_self, new Ray(safe, toPoint / distance), radius, distance, collisionMask, out RaycastHit hit))
                point = safe + toPoint / distance * Mathf.Max(0f, hit.distance - 0.02f);

            return point;
        }

        private static bool CanCook(GrenadeArchetype archetype) =>
            archetype != null && archetype.Stats.canCook && archetype.Stats.trigger != GrenadeTrigger.Impact;

        private static float ProjectileRadius(GrenadeProjectile projectile)
        {
            Collider collider = projectile.GetComponentInChildren<Collider>();
            return collider switch
            {
                SphereCollider sphere => sphere.radius * MaxScale(sphere.transform),
                CapsuleCollider capsule => capsule.radius * MaxScale(capsule.transform),
                BoxCollider box => Mathf.Min(box.size.x, box.size.y, box.size.z) * 0.5f * MaxScale(box.transform),
                _ => 0.05f,
            };
        }

        private static float MaxScale(Transform t)
        {
            Vector3 s = t.lossyScale;
            return Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        // --- Weapon -------------------------------------------------------------------------------

        private bool _blockedFiring;

        private void SetFiringBlocked(bool blocked)
        {
            if (firing == null || blocked == _blockedFiring)
                return;
            _blockedFiring = blocked;
            firing.enabled = !blocked;
        }

        public void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation)
        {
            float target = _state != State.Idle || Time.time < _lowerUntil ? 1f : 0f;
            _lower = Mathf.MoveTowards(_lower, target, lowerRate * deltaTime);
            if (_lower <= 0f)
                return;

            float eased = Mathf.SmoothStep(0f, 1f, _lower);
            position += loweredPosition * eased;
            rotation *= Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(loweredRotation), eased);
        }
    }
}
