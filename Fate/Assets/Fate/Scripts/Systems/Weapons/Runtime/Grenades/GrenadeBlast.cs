using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Something a blast reached. Damage and flash are reported, not applied - that's the game
    /// design layer (same as <see cref="WeaponHit"/>).
    /// </summary>
    public struct GrenadeHit
    {
        public GrenadeArchetype Archetype;
        public Transform Thrower;
        public Collider Collider;

        /// <summary>Nearest point of the target to the blast.</summary>
        public Vector3 Point;

        /// <summary>From the blast towards the target.</summary>
        public Vector3 Direction;

        public float Distance;

        /// <summary>Explosive only, after distance falloff.</summary>
        public float Damage;

        /// <summary>Flash only: seconds blinded, after distance and facing.</summary>
        public float FlashDuration;

        /// <summary>True if a character was hit (collider tagged with the hit-box tag).</summary>
        public bool IsCharacter;
    }

    /// <summary>A grenade going off.</summary>
    public struct GrenadeDetonation
    {
        public GrenadeArchetype Archetype;
        public int ThrowId;
        public Transform Thrower;
        public Vector3 Point;
        public Vector3 Normal;

        /// <summary>True on the thrower's machine - only then is <see cref="Hits"/> filled.</summary>
        public bool IsAuthority;

        /// <summary>One per character / rigidbody reached (the nearest of its colliders). Null on other players' machines.</summary>
        public List<GrenadeHit> Hits;
    }

    /// <summary>Works out what a grenade's blast reached and plays its effects.</summary>
    public static class GrenadeBlast
    {
        private static readonly Collider[] Overlaps = new Collider[128];
        private static readonly Dictionary<Object, int> Nearest = new();
        private static readonly List<GrenadeHit> Candidates = new();
        private static readonly HashSet<Rigidbody> Pushed = new();

        /// <summary>
        /// Pushes rigidbodies in range (on every machine, so loose props move for everyone) and,
        /// on the authority, fills <see cref="GrenadeDetonation.Hits"/>.
        /// </summary>
        public static void Resolve(ref GrenadeDetonation detonation, LayerMask mask, string characterTag)
        {
            GrenadeStats stats = detonation.Archetype.Stats;
            Vector3 centre = detonation.Point;
            int count = Physics.OverlapSphereNonAlloc(centre, stats.radius, Overlaps, mask, QueryTriggerInteraction.Ignore);

            Nearest.Clear();
            Candidates.Clear();
            Pushed.Clear();

            for (int i = 0; i < count; i++)
            {
                Collider collider = Overlaps[i];
                bool character = !string.IsNullOrEmpty(characterTag) && collider.CompareTag(characterTag);
                Rigidbody body = collider.attachedRigidbody;
                if (!character && body == null)
                    continue; // static world - nothing to report or push

                Vector3 point = NearestPoint(collider, centre);
                float distance = Vector3.Distance(centre, point);
                if (distance > stats.radius)
                    continue;

                if (stats.blockedByWalls && Blocked(centre, detonation.Normal, point, collider, mask))
                    continue;

                if (stats.payload == GrenadePayload.Explosive && body != null && !body.isKinematic && Pushed.Add(body))
                    body.AddExplosionForce(stats.force, centre, stats.radius, stats.upwardsModifier, ForceMode.Impulse);

                if (!detonation.IsAuthority || stats.payload == GrenadePayload.Smoke)
                    continue;

                // One hit per target: a character's hit boxes all belong to its CharacterController.
                Object key = character ? (Object)CharacterRoot(collider) : body;
                Vector3 direction = distance > 1e-4f ? (point - centre) / distance : Vector3.up;
                var hit = new GrenadeHit
                {
                    Archetype = detonation.Archetype,
                    Thrower = detonation.Thrower,
                    Collider = collider,
                    Point = point,
                    Direction = direction,
                    Distance = distance,
                    IsCharacter = character,
                };

                if (Nearest.TryGetValue(key, out int existing))
                {
                    if (Candidates[existing].Distance <= distance)
                        continue;
                    Candidates[existing] = hit;
                }
                else
                {
                    Nearest[key] = Candidates.Count;
                    Candidates.Add(hit);
                }
            }

            if (detonation.Hits == null)
                return;

            foreach (GrenadeHit candidate in Candidates)
            {
                GrenadeHit hit = candidate;
                float closeness = stats.falloff.Evaluate(Mathf.Clamp01(hit.Distance / stats.radius));
                switch (stats.payload)
                {
                    case GrenadePayload.Explosive:
                        hit.Damage = stats.damage * closeness;
                        break;

                    case GrenadePayload.Flash:
                        if (!hit.IsCharacter)
                            continue;
                        // Looking away halves it; facing it gives the full duration.
                        Transform root = CharacterRoot(hit.Collider);
                        float facing = Vector3.Dot(root.forward, -hit.Direction);
                        hit.FlashDuration = stats.flashDuration * closeness * Mathf.Lerp(0.5f, 1f, (facing + 1f) * 0.5f);
                        break;
                }

                detonation.Hits.Add(hit);
            }
        }

        private static Transform CharacterRoot(Collider collider)
        {
            var controller = collider.GetComponentInParent<CharacterController>();
            return controller != null ? controller.transform : collider.transform.root;
        }

        private static Vector3 NearestPoint(Collider collider, Vector3 centre)
        {
            // ClosestPoint only works on convex shapes.
            if (collider is MeshCollider { convex: false })
                return collider.bounds.ClosestPoint(centre);
            return collider.ClosestPoint(centre);
        }

        private static bool Blocked(Vector3 centre, Vector3 normal, Vector3 point, Collider target, LayerMask mask)
        {
            Vector3 start = centre + normal * 0.1f;
            Vector3 toTarget = point - start;
            float distance = toTarget.magnitude;
            if (distance < 0.05f)
                return false;

            if (!Physics.Raycast(start, toTarget / distance, out RaycastHit hit, distance - 0.02f, mask, QueryTriggerInteraction.Ignore))
                return false;

            // Hitting another part of the same character / body isn't cover.
            if (hit.collider == target)
                return false;
            if (target.attachedRigidbody != null && hit.collider.attachedRigidbody == target.attachedRigidbody)
                return false;
            var targetCharacter = target.GetComponentInParent<CharacterController>();
            return targetCharacter == null || !hit.collider.transform.IsChildOf(targetCharacter.transform);
        }

        /// <summary>Blast, sound, scorch mark and lingering effect - on every machine.</summary>
        public static void PlayEffects(GrenadeArchetype archetype, Vector3 point, Vector3 normal, LayerMask mask)
        {
            if (archetype == null)
                return;
            GrenadeAudioProfile audio = archetype.AudioProfile;

            Quaternion facing = Quaternion.FromToRotation(Vector3.up, normal);
            WeaponVfx blast = archetype.Vfx(WeaponVfxSlot.GrenadeBlast);
            if (blast != null)
                blast.Spawn(point, facing);
            OneShotAudio.Play(archetype.Sound(WeaponSoundSlot.GrenadeDetonation), point, audio != null ? audio.detonationSoundRange : 120f);

            WeaponVfx scorch = archetype.Vfx(WeaponVfxSlot.GrenadeScorch);
            if (scorch != null
                && Physics.Raycast(point + normal * 0.3f, -normal, out RaycastHit ground, 1.5f, mask, QueryTriggerInteraction.Ignore)
                && ground.rigidbody == null)
            {
                Quaternion onGround = Quaternion.FromToRotation(Vector3.up, ground.normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                scorch.Spawn(ground.point + ground.normal * 0.01f, onGround);
            }

            WeaponVfx lingering = archetype.Vfx(WeaponVfxSlot.GrenadeLingering);
            if (lingering != null)
                lingering.Spawn(point, Quaternion.identity);
        }
    }
}
