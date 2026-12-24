using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>The SoundCue entries weapon setups can pick from.</summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Effects/Sound Library", fileName = "SoundLibrary")]
    public class WeaponSoundLibrary : WeaponLibrary<WeaponSoundCue>
    {
    }
}
