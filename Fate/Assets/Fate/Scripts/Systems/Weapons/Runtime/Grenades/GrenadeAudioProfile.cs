using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A shareable set of grenade sounds. Grenades point at one, plus a <see cref="GrenadeVfxProfile"/>
    /// for effects, and can replace single slots. Field names match the slot names (the editor uses
    /// that to offer only fitting entries).
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Profiles/Grenade Audio Profile", fileName = "GrenadeAudio_")]
    public class GrenadeAudioProfile : ScriptableObject
    {
        [Header("Throwing")]
        [Tooltip("Pin pulled / grenade readied.")]
        public WeaponSoundCue grenadeReady;

        [Tooltip("Grenade leaves the hand.")]
        public WeaponSoundCue grenadeThrow;

        [Header("Flight")]
        [Tooltip("Looped on the projectile while it's live (fizzing fuse, beeping).")]
        public WeaponSoundCue grenadeFuse;

        [Tooltip("Played when it hits something hard enough.")]
        public WeaponSoundCue grenadeBounce;

        [Tooltip("Hits slower than this (m/s) make no bounce sound.")]
        [Min(0f)] public float bounceSoundMinSpeed = 1.5f;

        [Tooltip("Sticky grenades: played when it sticks.")]
        public WeaponSoundCue grenadeStick;

        [Header("Detonation")]
        public WeaponSoundCue grenadeDetonation;

        [Tooltip("How far the detonation sound carries (metres).")]
        [Min(1f)] public float detonationSoundRange = 120f;

        /// <summary>The slots a grenade audio profile has, in display order.</summary>
        public static readonly WeaponSoundSlot[] Slots =
        {
            WeaponSoundSlot.GrenadeReady, WeaponSoundSlot.GrenadeThrow, WeaponSoundSlot.GrenadeFuse,
            WeaponSoundSlot.GrenadeBounce, WeaponSoundSlot.GrenadeStick, WeaponSoundSlot.GrenadeDetonation,
        };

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
    }
}
