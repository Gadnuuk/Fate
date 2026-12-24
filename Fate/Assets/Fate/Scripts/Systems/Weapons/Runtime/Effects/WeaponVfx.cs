using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// One weapon visual effect (e.g. "Rifle muzzle flash", "Brass casing"): one or more prefab
    /// variations - one picked per spawn - and how long it lives. Listed in a
    /// <see cref="WeaponVfxLibrary"/> so weapon setups pick from known effects.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Effects/VFX", fileName = "VFX_")]
    public class WeaponVfx : ScriptableObject
    {
        [Tooltip("Which effect this is for - weapon setups only offer it in that slot.")]
        [SerializeField] private WeaponVfxSlot slot;

        [Tooltip("Variations; one is picked each time. A tracer needs a WeaponTracer; a casing a Rigidbody.")]
        [SerializeField] private GameObject[] prefabs = new GameObject[0];

        [Tooltip("Seconds before it's returned to the pool. Tracers use their own duration.")]
        [SerializeField] private float lifetime = 1f;

        [Tooltip("Size multiplier for every variation. Changes show at once in play mode, on effects already spawned too.")]
        [SerializeField, Range(MinScale, MaxScale)] private float scale = 1f;

        public const float MinScale = 0.05f;
        public const float MaxScale = 5f;

        public WeaponVfxSlot Slot => slot;
        public float Lifetime => lifetime;
        public float Scale => scale;

        /// <summary>One variation's prefab, or null if it has none - for effects that need their own copy rather than a pooled one (e.g. a trail that rides a grenade). Pass the copy to <see cref="Bind"/> so it follows <see cref="Scale"/>.</summary>
        public GameObject PickPrefab() => prefabs.Length == 0 ? null : prefabs[Random.Range(0, prefabs.Length)];

        /// <summary>Makes an instance of one of this effect's prefabs follow <see cref="Scale"/>.</summary>
        public void Bind(GameObject instance) => WeaponVfxScaler.Bind(instance, this);

        /// <summary>Spawns one variation from the pool, or returns null if it has none.</summary>
        public GameObject Spawn(Vector3 position, Quaternion rotation)
        {
            if (prefabs.Length == 0)
                return null;

            GameObject prefab = prefabs[Random.Range(0, prefabs.Length)];
            if (prefab == null)
                return null;

            float life = prefab.TryGetComponent(out WeaponTracer tracer) ? tracer.Duration : lifetime;
            GameObject instance = EffectPool.Spawn(prefab, position, rotation, life);
            Bind(instance);
            return instance;
        }
    }
}
