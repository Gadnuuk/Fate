using UnityEngine;
using UnityEngine.Serialization;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A base weapon: its model, class, base stats, and look and sound. Loot creates
    /// <see cref="WeaponInstance"/>s from archetypes; the archetype itself never changes at runtime.
    /// Weapon types are listed in the <see cref="WeaponCatalog"/> so they can be
    /// looked up by <see cref="Id"/> over the network.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Weapon Archetype", fileName = "WeaponArchetype")]
    public class WeaponArchetype : ScriptableObject
    {
        [Tooltip("Unique id used over the network and in saves. Leave empty to use the asset name.")]
        [SerializeField] private string id;

        [SerializeField] private string displayName;
        [SerializeField] private WeaponClass weaponClass;

        [Tooltip("The model shown in the hand and on the body.")]
        [SerializeField] private WeaponModel model;

        [Tooltip("Which of the model's optics is fitted (by name). Empty = the model's first optic, or its first sight.")]
        [SerializeField] private string optic;

        [Tooltip("Use the in-hand offset and rotation below instead of the model's (only when this weapon type needs to sit differently from others sharing the mesh).")]
        [SerializeField] private bool overrideInHandOffset;

        [SerializeField] private Vector3 inHandOffset;

        [Tooltip("Degrees.")]
        [SerializeField] private Vector3 inHandRotation;

        [SerializeField] private WeaponStats baseStats = new();

        [Header("Look and sound")]
        [Tooltip("The shared sounds (e.g. Rifle, Pistol).")]
        [SerializeField] private WeaponAudioProfile audioProfile;

        [Tooltip("The shared visual effects (e.g. Rifle, Shotgun).")]
        [FormerlySerializedAs("effectProfile")]
        [SerializeField] private WeaponVfxProfile vfxProfile;

        [Tooltip("Slots filled here replace the profiles', for this weapon type only.")]
        [SerializeField] private WeaponEffectSet effectOverrides = new();

        [Tooltip("Re-skins the model with this finish when spawned. Empty = the model's own materials.")]
        [SerializeField] private WeaponFinish finish;

        public string Id => string.IsNullOrEmpty(id) ? name : id;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public WeaponClass Class => weaponClass;
        public WeaponModel Model => model;
        public string Optic => optic;
        public bool OverridesInHandOffset => overrideInHandOffset;

        /// <summary>Where the gun sits relative to the hand point once drawn: the model's, unless overridden here.</summary>
        public Vector3 InHandOffset => overrideInHandOffset || model == null ? inHandOffset : model.InHandOffset;

        /// <summary>How the gun is turned in the hand once drawn (degrees): the model's, unless overridden here.</summary>
        public Vector3 InHandRotation => overrideInHandOffset || model == null ? inHandRotation : model.InHandRotation;
        public WeaponStats BaseStats => baseStats;
        public WeaponAudioProfile AudioProfile => audioProfile;
        public WeaponVfxProfile VfxProfile => vfxProfile;
        public WeaponEffectSet EffectOverrides => effectOverrides;
        public WeaponFinish Finish => finish;

        /// <summary>The sound for <paramref name="slot"/>: this type's override, else its audio profile's. May be null.</summary>
        public WeaponSoundCue Sound(WeaponSoundSlot slot)
        {
            WeaponSoundCue own = effectOverrides?.Get(slot);
            if (own != null)
                return own;
            return audioProfile != null ? audioProfile.Get(slot) : null;
        }

        /// <summary>The effect for <paramref name="slot"/>: this type's override, else its VFX profile's. May be null.</summary>
        public WeaponVfx Vfx(WeaponVfxSlot slot)
        {
            WeaponVfx own = effectOverrides?.Get(slot);
            if (own != null)
                return own;
            return vfxProfile != null ? vfxProfile.Get(slot) : null;
        }
    }
}
