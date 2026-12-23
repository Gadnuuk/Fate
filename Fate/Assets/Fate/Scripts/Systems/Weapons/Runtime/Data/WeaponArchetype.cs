using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A base weapon: its model, class, base stats and effects. Loot creates
    /// <see cref="WeaponInstance"/>s from archetypes; the archetype itself never changes at runtime.
    /// Archetypes live under Resources/<see cref="WeaponCatalog.ResourcesFolder"/> so they can be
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

        [SerializeField] private WeaponStats baseStats = new();
        [SerializeField] private WeaponEffectSet effects = new();

        public string Id => string.IsNullOrEmpty(id) ? name : id;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public WeaponClass Class => weaponClass;
        public WeaponModel Model => model;
        public WeaponStats BaseStats => baseStats;
        public WeaponEffectSet Effects => effects;
    }

    /// <summary>The look and sound of firing a weapon.</summary>
    [Serializable]
    public class WeaponEffectSet
    {
        public AudioClip fireSound;
        public GameObject muzzleFlash;
        public float muzzleFlashLifetime = 0.5f;

        [Tooltip("Spent casing, thrown from the model's casing port. Needs a Rigidbody.")]
        public GameObject casing;
        public float casingLifetime = 5f;

        [Tooltip("Streak from the muzzle to where the shot landed.")]
        public WeaponTracer tracer;

        [Tooltip("Spawned where a shot hits the world.")]
        public GameObject surfaceImpact;
        public float surfaceImpactLifetime = 15f;

        [Tooltip("Spawned where a shot hits a character (collider tagged HitBox).")]
        public GameObject fleshImpact;
        public float fleshImpactLifetime = 3f;

        [Header("Ammo")]
        [Tooltip("Trigger pulled on an empty magazine.")]
        public AudioClip dryFireSound;

        [Tooltip("Reload starts (magazine out).")]
        public AudioClip reloadStartSound;

        [Tooltip("Magazine in - or each round, when loading one at a time.")]
        public AudioClip reloadLoadSound;

        [Tooltip("Reload done (e.g. charging handle).")]
        public AudioClip reloadEndSound;
    }
}
