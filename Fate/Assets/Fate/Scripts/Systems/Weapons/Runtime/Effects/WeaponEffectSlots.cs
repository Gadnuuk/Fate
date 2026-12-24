namespace Fate.Systems.Weapons
{
    /// <summary>The sounds a weapon makes. A <see cref="WeaponSoundCue"/> is made for one of these.</summary>
    public enum WeaponSoundSlot
    {
        Fire,
        DryFire,
        ReloadStart,
        ReloadLoad,
        ReloadEnd,

        // Grenades (see GrenadeAudioProfile / GrenadeVfxProfile). Appended so the values above stay the same.
        GrenadeReady,
        GrenadeThrow,
        GrenadeFuse,
        GrenadeBounce,
        GrenadeStick,
        GrenadeDetonation,
    }

    /// <summary>The visual effects a weapon spawns. A <see cref="WeaponVfx"/> is made for one of these.</summary>
    public enum WeaponVfxSlot
    {
        MuzzleFlash,
        Casing,
        Tracer,
        SurfaceImpact,
        FleshImpact,

        // Grenades (see GrenadeAudioProfile / GrenadeVfxProfile). Appended so the values above stay the same.
        GrenadeTrail,
        GrenadeBlast,
        GrenadeScorch,
        GrenadeLingering,
    }
}
