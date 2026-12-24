using System;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A weapon type's own sound and effect changes, one per slot, on top of its
    /// <see cref="WeaponAudioProfile"/> and <see cref="WeaponVfxProfile"/>. Field names match the
    /// slot names (the editor uses that to offer only fitting library entries).
    /// </summary>
    [Serializable]
    public class WeaponEffectSet
    {
        public WeaponSoundCue fire;
        public WeaponSoundCue dryFire;
        public WeaponSoundCue reloadStart;

        [UnityEngine.Tooltip("Magazine in - or each round, when loading one at a time.")]
        public WeaponSoundCue reloadLoad;

        public WeaponSoundCue reloadEnd;

        public WeaponVfx muzzleFlash;
        public WeaponVfx casing;
        public WeaponVfx tracer;
        public WeaponVfx surfaceImpact;

        [UnityEngine.Tooltip("Where a shot hits a character (collider tagged HitBox).")]
        public WeaponVfx fleshImpact;

        public WeaponSoundCue Get(WeaponSoundSlot slot) => slot switch
        {
            WeaponSoundSlot.Fire => fire,
            WeaponSoundSlot.DryFire => dryFire,
            WeaponSoundSlot.ReloadStart => reloadStart,
            WeaponSoundSlot.ReloadLoad => reloadLoad,
            WeaponSoundSlot.ReloadEnd => reloadEnd,
            _ => null,
        };

        public void Set(WeaponSoundSlot slot, WeaponSoundCue value)
        {
            switch (slot)
            {
                case WeaponSoundSlot.Fire: fire = value; break;
                case WeaponSoundSlot.DryFire: dryFire = value; break;
                case WeaponSoundSlot.ReloadStart: reloadStart = value; break;
                case WeaponSoundSlot.ReloadLoad: reloadLoad = value; break;
                case WeaponSoundSlot.ReloadEnd: reloadEnd = value; break;
            }
        }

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

        /// <summary>Empties every sound slot.</summary>
        public void ClearSounds() => fire = dryFire = reloadStart = reloadLoad = reloadEnd = null;

        /// <summary>Empties every effect slot.</summary>
        public void ClearVfx() => muzzleFlash = casing = tracer = surfaceImpact = fleshImpact = null;

        public WeaponVfx Get(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.MuzzleFlash => muzzleFlash,
            WeaponVfxSlot.Casing => casing,
            WeaponVfxSlot.Tracer => tracer,
            WeaponVfxSlot.SurfaceImpact => surfaceImpact,
            WeaponVfxSlot.FleshImpact => fleshImpact,
            _ => null,
        };
    }
}
