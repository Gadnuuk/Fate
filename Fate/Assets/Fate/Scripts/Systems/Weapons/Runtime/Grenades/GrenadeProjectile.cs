using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A thrown grenade. Flies on its Rigidbody, bounces / sticks / goes off on impact as its
    /// archetype says, and runs its fuse. Only the thrower's copy (<see cref="IsAuthority"/>)
    /// decides when and where it goes off and what the blast hit; other players' copies fly the
    /// same throw for show and are told where it went off (see <see cref="GrenadeNetworkSync"/>).
    /// If that word never comes they go off by themselves a little late, with no hits.
    ///
    /// The prefab needs a Rigidbody and a Collider; the Grenade Creator builds it.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class GrenadeProjectile : MonoBehaviour
    {
        // How long a remote copy waits past its own fuse for the thrower's detonation.
        private const float RemoteGrace = 1f;

        // Anything still live after this goes off (an impact grenade that fell out of the world).
        private const float MaxLifetime = 30f;

        private const float BounceSoundInterval = 0.08f;

        [Tooltip("Loops the fuse sound and plays bounces. Optional.")]
        [SerializeField] private AudioSource audioSource;

        [Tooltip("The material slots a grenade type's finish replaces (set up by the Grenade Creator).")]
        [SerializeField] private List<WeaponModel.FinishSlot> finishSlots = new();

        [Tooltip("Where the profile's trail attaches. Empty = the root.")]
        [SerializeField] private Transform trailPoint;

        [Tooltip("Sticky: how far into the surface it settles, metres.")]
        [SerializeField] private float stickDepth = 0.02f;

        private Rigidbody _body;
        private GameObject _trail;
        private float _age;
        private float _lastBounceSound = -1f;
        private bool _detonated;
        private bool _launched;

        // Sticky: what it's stuck to, and where on it.
        private Transform _stuckTo;
        private Vector3 _stuckPosition;
        private Quaternion _stuckRotation;
        private bool _stuck;

        private Transform _thrower;
        private LayerMask _blastMask;
        private string _characterTag;

        public GrenadeArchetype Archetype { get; private set; }
        public int ThrowId { get; private set; }

        /// <summary>True on the thrower's machine: this copy decides detonation and hits.</summary>
        public bool IsAuthority { get; private set; }

        /// <summary>Seconds left on the fuse (Fuse and Sticky grenades).</summary>
        public float FuseRemaining { get; private set; }

        public Rigidbody Body => _body;
        public Transform Thrower => _thrower;

        /// <summary>Raised when it goes off - with hits on the authority, without on other copies.</summary>
        public event Action<GrenadeDetonation> Detonated;

        /// <summary>Raised for every grenade that goes off anywhere - for the camera (shake), AI hearing, the game design layer's damage.</summary>
        public static event Action<GrenadeDetonation> AnyDetonated;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => AnyDetonated = null;

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            if (audioSource == null)
                audioSource = GetComponent<AudioSource>();
        }

        /// <summary>Sends it on its way. <paramref name="fuse"/> is what's left of the fuse (less than the full time if it was cooked).</summary>
        public void Launch(GrenadeArchetype archetype, int throwId, Transform thrower, Vector3 velocity, Vector3 angularVelocity, float fuse,
            bool authority, LayerMask blastMask, string characterTag)
        {
            Archetype = archetype;
            ThrowId = throwId;
            IsAuthority = authority;
            FuseRemaining = fuse;
            _thrower = thrower;
            _blastMask = blastMask;
            _characterTag = characterTag;
            _launched = true;

            if (thrower != null)
                IgnoreCollisionsWith(thrower);

            _body.isKinematic = false;
            _body.interpolation = RigidbodyInterpolation.Interpolate;
            _body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _body.linearVelocity = velocity;
            _body.angularVelocity = angularVelocity;

            ApplyFinish(archetype.Finish);
            StartEffects(archetype);
        }

        private void IgnoreCollisionsWith(Transform thrower)
        {
            Collider[] mine = GetComponentsInChildren<Collider>();
            foreach (Collider theirs in thrower.GetComponentsInChildren<Collider>())
            {
                foreach (Collider own in mine)
                    Physics.IgnoreCollision(own, theirs);
            }
        }

        /// <summary>Same rule as <see cref="WeaponModel.ApplyFinish"/>: each finish slot takes the finish's material for it.</summary>
        private void ApplyFinish(WeaponFinish finish)
        {
            if (finish == null)
                return;

            foreach (WeaponModel.FinishSlot slot in finishSlots)
            {
                if (slot.renderer == null)
                    continue;
                Material[] materials = slot.renderer.sharedMaterials;
                Material material = finish.Get(slot.finishMaterial);
                if (slot.materialSlot < 0 || slot.materialSlot >= materials.Length || material == null)
                    continue;
                materials[slot.materialSlot] = material;
                slot.renderer.sharedMaterials = materials;
            }
        }

        private void StartEffects(GrenadeArchetype archetype)
        {
            // Its own copy, not a pooled one: it rides the projectile and is left behind to fade.
            WeaponVfx trail = archetype.Vfx(WeaponVfxSlot.GrenadeTrail);
            GameObject trailPrefab = trail != null ? trail.PickPrefab() : null;
            if (trailPrefab != null)
            {
                Transform point = trailPoint != null ? trailPoint : transform;
                _trail = Instantiate(trailPrefab, point.position, point.rotation, point);
                trail.Bind(_trail);
            }

            WeaponSoundCue fuse = archetype.Sound(WeaponSoundSlot.GrenadeFuse);
            if (fuse != null)
                fuse.PlayLoop(audioSource);
        }

        private void Update()
        {
            if (!_launched || _detonated)
                return;

            _age += Time.deltaTime;
            GrenadeStats stats = Archetype.Stats;

            if (stats.trigger != GrenadeTrigger.Impact)
                FuseRemaining -= Time.deltaTime;

            bool fuseOut = stats.trigger != GrenadeTrigger.Impact && FuseRemaining <= 0f;
            if (IsAuthority)
            {
                if (fuseOut || _age >= MaxLifetime)
                    Detonate(transform.position, SurfaceNormal());
            }
            else if ((fuseOut && FuseRemaining <= -RemoteGrace) || _age >= MaxLifetime + RemoteGrace)
            {
                // The thrower's word never came (packet lost, thrower left) - go off anyway, for show.
                Detonate(transform.position, SurfaceNormal());
            }
        }

        private void LateUpdate()
        {
            if (!_stuck || _detonated)
                return;

            if (_stuckTo == null)
            {
                // What it was stuck to is gone - drop.
                _stuck = false;
                _body.isKinematic = false;
                return;
            }

            transform.SetPositionAndRotation(_stuckTo.TransformPoint(_stuckPosition), _stuckTo.rotation * _stuckRotation);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (!_launched || _detonated || _stuck)
                return;

            GrenadeStats stats = Archetype.Stats;
            GrenadeAudioProfile audio = Archetype.AudioProfile;
            float bounceMinSpeed = audio != null ? audio.bounceSoundMinSpeed : 1.5f;
            ContactPoint contact = collision.GetContact(0);

            switch (stats.trigger)
            {
                case GrenadeTrigger.Impact:
                    if (IsAuthority && _age >= stats.armTime)
                    {
                        Detonate(contact.point + contact.normal * 0.05f, contact.normal);
                        return;
                    }
                    break;

                case GrenadeTrigger.Sticky:
                    Stick(collision.transform, contact);
                    PlaySound(Archetype.Sound(WeaponSoundSlot.GrenadeStick));
                    return;
            }

            if (collision.relativeVelocity.magnitude >= bounceMinSpeed && Time.time - _lastBounceSound >= BounceSoundInterval)
            {
                _lastBounceSound = Time.time;
                PlaySound(Archetype.Sound(WeaponSoundSlot.GrenadeBounce), Mathf.Clamp01(collision.relativeVelocity.magnitude / 10f));
            }
        }

        private void Stick(Transform surface, ContactPoint contact)
        {
            _stuck = true;
            _body.isKinematic = true;
            transform.position = contact.point - contact.normal * stickDepth;
            transform.rotation = Quaternion.FromToRotation(Vector3.up, contact.normal);
            _stuckTo = surface;
            _stuckPosition = surface.InverseTransformPoint(transform.position);
            _stuckRotation = Quaternion.Inverse(surface.rotation) * transform.rotation;
        }

        private void PlaySound(WeaponSoundCue cue, float volume = 1f)
        {
            if (cue == null)
                return;
            if (audioSource != null)
                cue.Play(audioSource, volume);
            else
                OneShotAudio.Play(cue, transform.position, 30f, volume);
        }

        /// <summary>The surface under it (for orienting the blast), or up.</summary>
        private Vector3 SurfaceNormal()
        {
            if (_stuck)
                return transform.up;
            return Physics.Raycast(transform.position + Vector3.up * 0.1f, Vector3.down, out RaycastHit hit, 0.6f, _blastMask, QueryTriggerInteraction.Ignore)
                ? hit.normal
                : Vector3.up;
        }

        /// <summary>
        /// Goes off at <paramref name="point"/>. On the authority the blast's hits are worked out
        /// and reported; on other copies (told by the network) only the effects and physics push
        /// play. Destroys the projectile.
        /// </summary>
        public void Detonate(Vector3 point, Vector3 normal)
        {
            if (_detonated)
                return;
            _detonated = true;

            var detonation = new GrenadeDetonation
            {
                Archetype = Archetype,
                ThrowId = ThrowId,
                Thrower = _thrower,
                Point = point,
                Normal = normal,
                IsAuthority = IsAuthority,
                Hits = IsAuthority ? new List<GrenadeHit>() : null,
            };

            GrenadeBlast.Resolve(ref detonation, _blastMask, _characterTag);
            GrenadeBlast.PlayEffects(Archetype, point, normal, _blastMask);

            Detonated?.Invoke(detonation);
            AnyDetonated?.Invoke(detonation);

            ReleaseTrail();
            Destroy(gameObject);
        }

        private void ReleaseTrail()
        {
            if (_trail == null)
                return;

            _trail.transform.SetParent(null, true);
            foreach (ParticleSystem particles in _trail.GetComponentsInChildren<ParticleSystem>())
                particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            foreach (TrailRenderer trailRenderer in _trail.GetComponentsInChildren<TrailRenderer>())
                trailRenderer.emitting = false;
            foreach (Light light in _trail.GetComponentsInChildren<Light>())
                light.enabled = false;

            WeaponVfx trail = Archetype.Vfx(WeaponVfxSlot.GrenadeTrail);
            float linger = trail != null ? trail.Lifetime : 1f;
            Destroy(_trail, linger);
            _trail = null;
        }
    }
}
