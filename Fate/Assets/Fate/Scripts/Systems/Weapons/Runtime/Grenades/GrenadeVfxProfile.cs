using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A shareable set of grenade visual effects, plus the camera shake its blast gives. Grenades
    /// point at one, plus a <see cref="GrenadeAudioProfile"/> for sounds, and can replace single
    /// slots. The grenade's material look is a <see cref="WeaponFinish"/> on its <see cref="GrenadeArchetype"/>.
    /// Field names match the slot names (the editor uses that to offer only fitting entries).
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Profiles/Grenade VFX Profile", fileName = "GrenadeVfx_")]
    public class GrenadeVfxProfile : ScriptableObject
    {
        [Tooltip("Rides the projectile while it flies (trail, blinking light, sparks); left behind to fade when it goes off. Its lifetime is how long it lingers after that.")]
        public WeaponVfx grenadeTrail;

        [Tooltip("The blast (particles, light...), facing up along the surface it went off on.")]
        public WeaponVfx grenadeBlast;

        [Tooltip("Mark left on the ground under the blast.")]
        public WeaponVfx grenadeScorch;

        [Tooltip("Left at the blast point for its lifetime (smoke cloud, fire).")]
        public WeaponVfx grenadeLingering;

        [Header("Camera")]
        [Tooltip("Strength of the screen shake for a viewer at the centre of the blast (0 = none), fading out to the edge of Shake Range. Not read by the camera yet.")]
        [Min(0f)] public float cameraShake = 1f;

        [Min(0f)] public float shakeRange = 25f;

        /// <summary>The slots a grenade VFX profile has, in display order.</summary>
        public static readonly WeaponVfxSlot[] Slots =
        {
            WeaponVfxSlot.GrenadeTrail, WeaponVfxSlot.GrenadeBlast, WeaponVfxSlot.GrenadeScorch, WeaponVfxSlot.GrenadeLingering,
        };

        public WeaponVfx Get(WeaponVfxSlot slot) => slot switch
        {
            WeaponVfxSlot.GrenadeTrail => grenadeTrail,
            WeaponVfxSlot.GrenadeBlast => grenadeBlast,
            WeaponVfxSlot.GrenadeScorch => grenadeScorch,
            WeaponVfxSlot.GrenadeLingering => grenadeLingering,
            _ => null,
        };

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
    }
}
