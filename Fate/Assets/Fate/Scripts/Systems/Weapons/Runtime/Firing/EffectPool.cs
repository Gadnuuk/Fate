using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Reuses short-lived effect objects (muzzle flashes, casings, impacts, tracers) instead of
    /// creating and destroying one per shot, which the FPS/TPS kit did.
    /// </summary>
    public static class EffectPool
    {
        private static readonly Dictionary<GameObject, Stack<PooledEffect>> Pools = new();

        // Static state survives play sessions when domain reload is off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Pools.Clear();

        /// <summary>Shows <paramref name="prefab"/> for <paramref name="lifetime"/> seconds, then returns it to the pool.</summary>
        public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, float lifetime, Transform parent = null)
        {
            if (prefab == null)
                return null;

            if (!Pools.TryGetValue(prefab, out Stack<PooledEffect> pool))
                Pools[prefab] = pool = new Stack<PooledEffect>();

            PooledEffect effect = null;
            while (pool.Count > 0 && effect == null)
                effect = pool.Pop(); // skip any destroyed with what they were stuck to

            if (effect == null)
            {
                GameObject instance = Object.Instantiate(prefab);
                effect = instance.AddComponent<PooledEffect>();
                effect.Prefab = prefab;
            }

            Transform t = effect.transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(position, rotation);
            effect.Restart(lifetime);
            return effect.gameObject;
        }

        internal static void Return(PooledEffect effect)
        {
            effect.gameObject.SetActive(false);
            effect.transform.SetParent(null, false);
            if (Pools.TryGetValue(effect.Prefab, out Stack<PooledEffect> pool))
                pool.Push(effect);
        }
    }

    /// <summary>Added to pooled effect instances by <see cref="EffectPool"/>; returns them when their time is up.</summary>
    public sealed class PooledEffect : MonoBehaviour
    {
        internal GameObject Prefab;
        private float _remaining;

        internal void Restart(float lifetime)
        {
            _remaining = lifetime;
            gameObject.SetActive(true);

            foreach (Rigidbody body in GetComponentsInChildren<Rigidbody>())
            {
                if (body.isKinematic)
                    continue;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            foreach (ParticleSystem particles in GetComponentsInChildren<ParticleSystem>())
            {
                particles.Clear(true);
                particles.Play(true);
            }
        }

        private void Update()
        {
            _remaining -= Time.deltaTime;
            if (_remaining <= 0f)
                EffectPool.Return(this);
        }
    }
}
