using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A shareable set of gun sounds (e.g. "Rifle", "Pistol", "Suppressed"). Weapon types point at
    /// one, plus a <see cref="WeaponVfxProfile"/> for effects, and can replace single slots.
    /// Field names match the slot names (the editor uses that to offer only fitting entries).
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Profiles/Weapon Audio Profile", fileName = "WeaponAudio_")]
    public class WeaponAudioProfile : ScriptableObject
    {
        public WeaponSoundCue fire;
        public WeaponSoundCue dryFire;
        public WeaponSoundCue reloadStart;

        [Tooltip("Magazine in - or each round, when loading one at a time.")]
        public WeaponSoundCue reloadLoad;

        public WeaponSoundCue reloadEnd;

        /// <summary>The slots a weapon audio profile has, in display order.</summary>
        public static readonly WeaponSoundSlot[] Slots =
        {
            WeaponSoundSlot.Fire, WeaponSoundSlot.DryFire, WeaponSoundSlot.ReloadStart, WeaponSoundSlot.ReloadLoad, WeaponSoundSlot.ReloadEnd,
        };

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
    }
}
