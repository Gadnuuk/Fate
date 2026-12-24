using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Draws where a grenade will fly while it's being readied: the arc up to its first hit, and
    /// an optional marker there sized to the blast radius. Bounces aren't predicted - the arc is
    /// exact for impact grenades and the first leg for the rest.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class GrenadeTrajectory : MonoBehaviour
    {
        [SerializeField] private LineRenderer line;

        [Tooltip("Optional. Placed where the arc lands, scaled to the blast's diameter.")]
        [SerializeField] private Transform landingMarker;

        [SerializeField] private LayerMask collisionMask = ~0;

        [Tooltip("Seconds of flight to draw at most.")]
        [SerializeField] private float maxTime = 4f;

        [SerializeField] private float timeStep = 0.03f;

        private Vector3[] _points = new Vector3[0];

        public LayerMask CollisionMask => collisionMask;

        private void Reset()
        {
            line = GetComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.widthMultiplier = 0.03f;
            line.positionCount = 0;
        }

        private void Awake()
        {
            if (line == null)
                line = GetComponent<LineRenderer>();
            Hide();
        }

        /// <param name="self">The thrower - its own colliders are ignored.</param>
        /// <param name="radius">The projectile's radius (the arc stops where it would touch).</param>
        /// <param name="drag">The projectile Rigidbody's linear damping.</param>
        /// <param name="blastRadius">For the landing marker's size.</param>
        public void Show(Transform self, Vector3 origin, Vector3 velocity, float radius, float drag, float blastRadius)
        {
            int maxSteps = Mathf.Max(2, Mathf.CeilToInt(maxTime / Mathf.Max(0.005f, timeStep)) + 1);
            if (_points.Length != maxSteps)
                _points = new Vector3[maxSteps];

            Vector3 position = origin;
            Vector3 gravity = Physics.gravity;
            int count = 1;
            _points[0] = position;
            bool landed = false;
            RaycastHit landing = default;

            for (int i = 1; i < maxSteps; i++)
            {
                velocity += gravity * timeStep;
                velocity *= 1f / (1f + drag * timeStep); // matches Rigidbody linear damping
                Vector3 step = velocity * timeStep;
                float length = step.magnitude;

                if (length > 1e-5f && CharacterPhysics.SphereCast(self, new Ray(position, step / length), radius, length, collisionMask, out landing))
                {
                    _points[count++] = landing.point + landing.normal * radius;
                    landed = true;
                    break;
                }

                position += step;
                _points[count++] = position;
            }

            line.enabled = true;
            line.positionCount = count;
            line.SetPositions(_points);

            if (landingMarker != null)
            {
                landingMarker.gameObject.SetActive(landed);
                if (landed)
                {
                    landingMarker.SetPositionAndRotation(landing.point + landing.normal * 0.02f, Quaternion.FromToRotation(Vector3.up, landing.normal));
                    float size = blastRadius * 2f;
                    landingMarker.localScale = new Vector3(size, size, size);
                }
            }
        }

        public void Hide()
        {
            if (line != null)
            {
                line.positionCount = 0;
                line.enabled = false;
            }

            if (landingMarker != null)
                landingMarker.gameObject.SetActive(false);
        }
    }
}
