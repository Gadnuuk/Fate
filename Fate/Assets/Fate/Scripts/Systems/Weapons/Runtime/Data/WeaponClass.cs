using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A kind of weapon that handles the same way - e.g. Rifle (assault rifles, DMRs), Shotgun, SMG, Sniper,
    /// Sidearm (pistols, revolvers). Behaviour only: every weapon of a class is held and drawn
    /// alike. Where it's shown on the body is cosmetic (<see cref="preferredMounts"/>), and what a
    /// player is allowed to carry is the game design layer's business, not this one's.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Weapon Class", fileName = "WeaponClass")]
    public class WeaponClass : ScriptableObject
    {
        [SerializeField] private string displayName;

        [Tooltip("Where weapons of this class are shown when carried, best first. The first free one is used; with none free the weapon is carried but not shown. Mounts can be shared between classes.")]
        [SerializeField] private WeaponMount[] preferredMounts = new WeaponMount[0];

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public WeaponMount[] PreferredMounts => preferredMounts;
    }
}
