using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A sight on a weapon: where the eye goes when aiming down it, how the weapon is turned
    /// (for canted sights), and an optional scope camera that renders the magnified view.
    /// Replaces the FPS/TPS kit's WeaponSight + ScopeSightEnabler.
    /// </summary>
    public class WeaponSightPoint : MonoBehaviour
    {
        [Tooltip("Extra rotation applied to the weapon while aiming through this sight, e.g. z = 45 for a canted sight.")]
        [SerializeField] private Vector3 rotation;

        [Tooltip("Optional. Renders the scope picture; only on while aiming through this sight.")]
        [SerializeField] private Camera scopeCamera;

        public Vector3 Rotation => rotation;

        /// <summary>Replaces the aim rotation on this instance (e.g. an optic remounted upright no longer needs its cant).</summary>
        public void SetRotation(Vector3 value) => rotation = value;

        /// <summary>Turns the scope camera on or off.</summary>
        public void SetLive(bool live)
        {
            if (scopeCamera != null)
                scopeCamera.enabled = live;
        }
    }
}
