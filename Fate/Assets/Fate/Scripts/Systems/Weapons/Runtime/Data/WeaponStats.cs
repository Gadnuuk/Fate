using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    public enum WeaponFireMode
    {
        /// <summary>One shot per trigger press.</summary>
        Single,

        /// <summary>Fires while the trigger is held.</summary>
        Automatic,

        /// <summary>A burst of <see cref="WeaponStats.burstCount"/> shots per press.</summary>
        Burst,
    }

    /// <summary>
    /// Everything that decides how a weapon behaves. An archetype holds the base values; each
    /// <see cref="WeaponInstance"/> has its own copy, so loot rolls can change any of them.
    /// </summary>
    [Serializable]
    public class WeaponStats
    {
        [Header("Damage")]
        [Tooltip("Damage per pellet. The weapon layer only reports it on hits; the game design layer applies it.")]
        public float damage = 10f;

        [Tooltip("Push given to rigidbodies that are hit, per pellet.")]
        public float impactForce = 1000f;

        [Header("Firing")]
        public WeaponFireMode fireMode = WeaponFireMode.Automatic;

        [Tooltip("Seconds between shots.")]
        public float fireInterval = 0.1f;

        [Tooltip("Burst mode: shots per trigger press.")]
        public int burstCount = 3;

        [Tooltip("Pellets per shot - more than 1 for shotguns.")]
        public int pellets = 1;

        [Tooltip("Random spread cone, in degrees either side of the aim, when firing from the hip.")]
        public float spread;

        [Tooltip("Spread multiplier while aiming down sights.")]
        public float aimedSpreadMultiplier = 0.5f;

        [Tooltip("How far a shot can hit, in metres.")]
        public float range = 1000f;

        [Header("Ammo")]
        [Tooltip("Rounds a full magazine holds. 0 or less = never runs out, never reloads.")]
        public int magazineSize = 30;

        [Tooltip("Rounds used per shot (a shotgun's pellets are one round).")]
        public int ammoPerShot = 1;

        [Tooltip("Loads one round at a time (shotguns): each can be fired before the reload ends.")]
        public bool loadOneAtATime;

        [Tooltip("Seconds to reload from empty. One-at-a-time: the time to get into and out of the reload.")]
        public float reloadTime = 2f;

        [Tooltip("Seconds to reload with rounds still in the magazine. Ignored when loading one at a time.")]
        public float tacticalReloadTime = 1.6f;

        [Range(0f, 1f)]
        [Tooltip("How far through the reload the magazine is refilled. Cancelling before this point loads nothing.")]
        public float reloadCommitPoint = 0.75f;

        [Tooltip("One-at-a-time: seconds per round loaded.")]
        public float roundLoadTime = 0.5f;

        [Header("Handling")]
        [Tooltip("Speed of the put-away and draw animations for this weapon (like Destiny's handling). Higher = faster swaps. The Character Creator shows the resulting seconds.")]
        public float switchSpeed = 1f;

        public WeaponRecoilProfile recoil = new();

        [Tooltip("Degrees the weapon lags behind fast turns at full look speed.")]
        public float swayStrength = 4f;

        [Tooltip("How quickly sway catches up. Higher = tighter.")]
        public float swaySmoothing = 3f;

        [Tooltip("How far in front of the eye the weapon reaches, for keeping it out of walls.")]
        public float wallCheckLength = 0.8f;

        [Tooltip("How far it can slide back from a wall before it's lowered instead.")]
        public float wallMaxPullBack = 0.1f;

        /// <summary>A copy of the numbers. The recoil profile is shared with the original - curves aren't rolled.</summary>
        public WeaponStats Clone()
        {
            var copy = (WeaponStats)MemberwiseClone();
            copy.recoil = recoil;
            return copy;
        }
    }
}
