using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>Physics queries that skip the character's own colliders (hit boxes, weapons it carries).</summary>
    public static class CharacterPhysics
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        /// <summary>Nearest hit along the ray that isn't part of <paramref name="self"/>'s hierarchy.</summary>
        public static bool Raycast(Transform self, Ray ray, float distance, LayerMask mask, out RaycastHit hit) =>
            SphereCast(self, ray, 0f, distance, mask, out hit);

        /// <summary>Nearest sphere-cast hit along the ray that isn't part of <paramref name="self"/>'s hierarchy. A radius of 0 is a raycast.</summary>
        public static bool SphereCast(Transform self, Ray ray, float radius, float distance, LayerMask mask, out RaycastHit hit)
        {
            int count = radius > 0f
                ? Physics.SphereCastNonAlloc(ray, radius, Hits, distance, mask, QueryTriggerInteraction.Ignore)
                : Physics.RaycastNonAlloc(ray, Hits, distance, mask, QueryTriggerInteraction.Ignore);

            hit = default;
            float nearest = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit candidate = Hits[i];
                if (candidate.distance >= nearest)
                    continue;
                if (self != null && candidate.collider.transform.IsChildOf(self))
                    continue;

                // A sphere cast starting inside a collider reports distance 0 with no point; treat it as touching at the origin.
                if (candidate.distance == 0f && candidate.point == Vector3.zero)
                    candidate.point = ray.origin;

                nearest = candidate.distance;
                hit = candidate;
                found = true;
            }

            return found;
        }
    }
}
