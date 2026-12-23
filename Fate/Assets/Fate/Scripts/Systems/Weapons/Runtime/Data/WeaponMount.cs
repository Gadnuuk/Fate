using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A place on the body where a carried weapon is shown - Back Right, Back Left, Chest, Hip.
    /// Cosmetic: any <see cref="WeaponClass"/> can use any mount. Holds the animations for
    /// reaching there, since putting a weapon on your back looks the same whatever it is. Each
    /// character maps mounts to its own bones (<see cref="CharacterWeaponMounts"/>).
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Weapon Mount", fileName = "WeaponMount")]
    public class WeaponMount : ScriptableObject
    {
        [SerializeField] private string displayName;

        [Tooltip("Animator state (on the weapon layer) that puts the held weapon away to this mount.")]
        [SerializeField] private string putAwayState;

        [Tooltip("Animator state (on the weapon layer) that draws a weapon from this mount.")]
        [SerializeField] private string drawState;

        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public string PutAwayState => putAwayState;
        public string DrawState => drawState;
    }
}
