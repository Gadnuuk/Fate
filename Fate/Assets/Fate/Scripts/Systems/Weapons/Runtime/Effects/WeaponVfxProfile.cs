using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A shareable set of gun visual effects (e.g. "Rifle", "Shotgun", "Suppressed"). Weapon types
    /// point at one, plus a <see cref="WeaponAudioProfile"/> for sounds, and can replace single
    /// slots. Field names match the slot names (the editor uses that to offer only fitting entries).
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Profiles/Weapon VFX Profile", fileName = "WeaponVfx_")]
    public class WeaponVfxProfile : ScriptableObject
    {
        public WeaponVfx muzzleFlash;
        public WeaponVfx casing;
        public WeaponVfx tracer;
        public WeaponVfx surfaceImpact;

        [Tooltip("Where a shot hits a character (collider tagged HitBox).")]
        public WeaponVfx fleshImpact;

        /// <summary>The slots a weapon VFX profile has, in display order.</summary>
        public static readonly WeaponVfxSlot[] Slots =
        {
            WeaponVfxSlot.MuzzleFlash, WeaponVfxSlot.Casing, WeaponVfxSlot.Tracer, WeaponVfxSlot.SurfaceImpact, WeaponVfxSlot.FleshImpact,
        };

        public WeaponVfx Get(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.MuzzleFlash => muzzleFlash,
            WeaponVfxSlot.Casing => casing,
            WeaponVfxSlot.Tracer => tracer,
            WeaponVfxSlot.SurfaceImpact => surfaceImpact,
            WeaponVfxSlot.FleshImpact => fleshImpact,
            _ => null,
        };

        public void Set(WeaponVfxSlot slot, WeaponVfx value)
        {
            switch (slot)
            {
                case WeaponVfxSlot.MuzzleFlash: muzzleFlash = value; break;
                case WeaponVfxSlot.Casing: casing = value; break;
                case WeaponVfxSlot.Tracer: tracer = value; break;
                case WeaponVfxSlot.SurfaceImpact: surfaceImpact = value; break;
                case WeaponVfxSlot.FleshImpact: fleshImpact = value; break;
            }
        }
    }
}
