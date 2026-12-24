using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A kind of grenade: its projectile, how it's thrown, what sets it off, its blast, its look
    /// (a <see cref="WeaponFinish"/>, as for guns), its sounds (a <see cref="GrenadeAudioProfile"/>)
    /// and its effects (a <see cref="GrenadeVfxProfile"/>), with per-slot changes of its own.
    /// Grenades are listed in the <see cref="GrenadeCatalog"/> so the network
    /// can refer to them by <see cref="Id"/>. Made and edited with Fate > Tools > Grenade Creator.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Grenade Archetype", fileName = "GrenadeArchetype")]
    public class GrenadeArchetype : ScriptableObject
    {
        [Tooltip("Unique id used over the network and in saves. Leave empty to use the asset name.")]
        [SerializeField] private string id;

        [SerializeField] private string displayName;

        [Tooltip("Optional. For the HUD / loadout screens.")]
        [SerializeField] private Sprite icon;

        [Tooltip("The thrown object: Rigidbody + Collider + GrenadeProjectile.")]
        [SerializeField] private GrenadeProjectile projectile;

        [SerializeField] private GrenadeStats stats = new();

        [Tooltip("Re-skins the projectile's finish slots when thrown. Empty = the mesh's own materials.")]
        [SerializeField] private WeaponFinish finish;

        [Tooltip("The shared sounds. Swap for another profile without touching the stats.")]
        [SerializeField] private GrenadeAudioProfile audioProfile;

        [Tooltip("The shared visual effects (and blast camera shake).")]
        [FormerlySerializedAs("effects")]
        [SerializeField] private GrenadeVfxProfile vfxProfile;

        [Tooltip("Slots filled here replace the profiles', for this grenade only.")]
        [SerializeField] private GrenadeEffectSet effectOverrides = new();

        public string Id => string.IsNullOrEmpty(id) ? name : id;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public Sprite Icon => icon;
        public GrenadeProjectile Projectile => projectile;
        public GrenadeStats Stats => stats;
        public WeaponFinish Finish => finish;
        public GrenadeAudioProfile AudioProfile => audioProfile;
        public GrenadeVfxProfile VfxProfile => vfxProfile;
        public GrenadeEffectSet EffectOverrides => effectOverrides;

        /// <summary>The sound for <paramref name="slot"/>: this grenade's override, else its audio profile's. May be null.</summary>
        public WeaponSoundCue Sound(WeaponSoundSlot slot)
        {
            WeaponSoundCue own = effectOverrides?.Get(slot);
            if (own != null)
                return own;
            return audioProfile != null ? audioProfile.Get(slot) : null;
        }

        /// <summary>The effect for <paramref name="slot"/>: this grenade's override, else its VFX profile's. May be null.</summary>
        public WeaponVfx Vfx(WeaponVfxSlot slot)
        {
            WeaponVfx own = effectOverrides?.Get(slot);
            if (own != null)
                return own;
            return vfxProfile != null ? vfxProfile.Get(slot) : null;
        }
    }

    /// <summary>What sets a grenade off.</summary>
    public enum GrenadeTrigger
    {
        /// <summary>Goes off when the fuse runs out, bouncing until then.</summary>
        Fuse,

        /// <summary>Goes off on the first solid hit (after <see cref="GrenadeStats.armTime"/>).</summary>
        Impact,

        /// <summary>Sticks to whatever it hits first, then goes off when the fuse runs out.</summary>
        Sticky,
    }

    /// <summary>What the detonation does. Damage and status effects are reported, not applied - that's the game design layer.</summary>
    public enum GrenadePayload
    {
        /// <summary>Damage and knockback in the blast radius.</summary>
        Explosive,

        /// <summary>No damage; the profile's lingering effect (smoke) blocks sight for its duration.</summary>
        Smoke,

        /// <summary>No damage; characters who can see it are reported as flashed, more the closer and more head-on.</summary>
        Flash,
    }

    [Serializable]
    public class GrenadeStats
    {
        [Header("Carrying")]
        [Tooltip("Most of this grenade a character can carry.")]
        [Min(1)] public int maxCarried = 3;

        [Tooltip("Seconds after a throw before another grenade can be readied.")]
        [Min(0f)] public float throwCooldown = 0.8f;

        [Header("Throw")]
        [Tooltip("Launch speed in m/s.")]
        [Min(0f)] public float throwSpeed = 18f;

        [Tooltip("Degrees the throw is tilted above the aim, so a level aim still lobs.")]
        [Range(-30f, 60f)] public float throwAngle = 8f;

        [Tooltip("How much of the thrower's own movement is added to the grenade.")]
        [Range(0f, 1f)] public float inheritVelocity = 0.6f;

        [Tooltip("Spin given on release, degrees per second.")]
        public float spin = 540f;

        [Tooltip("Seconds between letting go of the button and the grenade leaving the hand (wind-up).")]
        [Min(0f)] public float releaseDelay = 0.12f;

        [Header("Trigger")]
        public GrenadeTrigger trigger = GrenadeTrigger.Fuse;

        [Tooltip("Seconds from the pin being pulled (cooking) or the throw (no cooking) to detonation. Fuse and Sticky only.")]
        [Min(0.05f)] public float fuseTime = 3.5f;

        [Tooltip("Hold the button to cook: the fuse starts when you start holding. Hold too long and it goes off in your hand.")]
        public bool canCook = true;

        [Tooltip("Impact only: seconds after the throw before a hit sets it off, so it can't go off in the thrower's face.")]
        [Min(0f)] public float armTime = 0.15f;

        [Header("Blast")]
        public GrenadePayload payload = GrenadePayload.Explosive;

        [Tooltip("Metres. Characters and rigidbodies inside are affected.")]
        [Min(0.1f)] public float radius = 6f;

        [Tooltip("Damage at the centre (Explosive).")]
        [Min(0f)] public float damage = 120f;

        [Tooltip("Damage multiplier by distance (0 = centre, 1 = edge of the radius).")]
        public AnimationCurve falloff = AnimationCurve.EaseInOut(0f, 1f, 1f, 0f);

        [Tooltip("Push given to rigidbodies at the centre.")]
        [Min(0f)] public float force = 900f;

        [Tooltip("Lift added to the push so things get thrown up, not just sideways.")]
        [Min(0f)] public float upwardsModifier = 0.6f;

        [Tooltip("Walls between the blast and a target protect it.")]
        public bool blockedByWalls = true;

        [Tooltip("Flash: seconds a target is blinded at the centre, looking straight at it.")]
        [Min(0f)] public float flashDuration = 4f;
    }
}
