using System;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A grenade's own sound and effect changes, one per slot, on top of its
    /// <see cref="GrenadeAudioProfile"/> and <see cref="GrenadeVfxProfile"/> - the grenade
    /// counterpart of <see cref="WeaponEffectSet"/>. Field names match the slot names (the editor uses
    /// that to offer only fitting library entries).
    /// </summary>
    [Serializable]
    public class GrenadeEffectSet
    {
        public WeaponSoundCue grenadeReady;
        public WeaponSoundCue grenadeThrow;
        public WeaponSoundCue grenadeFuse;
        public WeaponSoundCue grenadeBounce;
        public WeaponSoundCue grenadeStick;
        public WeaponSoundCue grenadeDetonation;

        public WeaponVfx grenadeTrail;
        public WeaponVfx grenadeBlast;
        public WeaponVfx grenadeScorch;
        public WeaponVfx grenadeLingering;

        public WeaponSoundCue Get(WeaponSoundSlot slot) => slot switch
        {
            WeaponSoundSlot.GrenadeReady => grenadeReady,
            WeaponSoundSlot.GrenadeThrow => grenadeThrow,
            WeaponSoundSlot.GrenadeFuse => grenadeFuse,
            WeaponSoundSlot.GrenadeBounce => grenadeBounce,
            WeaponSoundSlot.GrenadeStick => grenadeStick,
            WeaponSoundSlot.GrenadeDetonation => grenadeDetonation,
            _ => null,
        };

        public WeaponVfx Get(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.GrenadeTrail => grenadeTrail,
            WeaponVfxSlot.GrenadeBlast => grenadeBlast,
            WeaponVfxSlot.GrenadeScorch => grenadeScorch,
            WeaponVfxSlot.GrenadeLingering => grenadeLingering,
            _ => null,
        };

        public void Set(WeaponSoundSlot slot, WeaponSoundCue value)
        {
            switch (slot)
            {
                case WeaponSoundSlot.GrenadeReady: grenadeReady = value; break;
                case WeaponSoundSlot.GrenadeThrow: grenadeThrow = value; break;
                case WeaponSoundSlot.GrenadeFuse: grenadeFuse = value; break;
                case WeaponSoundSlot.GrenadeBounce: grenadeBounce = value; break;
                case WeaponSoundSlot.GrenadeStick: grenadeStick = value; break;
                case WeaponSoundSlot.GrenadeDetonation: grenadeDetonation = value; break;
            }
        }

        public void Set(WeaponVfxSlot slot, WeaponVfx value)
        {
            switch (slot)
            {
                case WeaponVfxSlot.GrenadeTrail: grenadeTrail = value; break;
                case WeaponVfxSlot.GrenadeBlast: grenadeBlast = value; break;
                case WeaponVfxSlot.GrenadeScorch: grenadeScorch = value; break;
                case WeaponVfxSlot.GrenadeLingering: grenadeLingering = value; break;
            }
        }

        /// <summary>Empties every sound slot.</summary>
        public void ClearSounds() => grenadeReady = grenadeThrow = grenadeFuse = grenadeBounce = grenadeStick = grenadeDetonation = null;

        /// <summary>Empties every effect slot.</summary>
        public void ClearVfx() => grenadeTrail = grenadeBlast = grenadeScorch = grenadeLingering = null;
    }
}
