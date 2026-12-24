using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// PLACEHOLDER until the game design layer: what the weapon select keys mean is a design
    /// decision (e.g. "1 = primary"), so it belongs there. For now key N draws the N-th carried
    /// weapon, and next / the scroll wheel cycle through them in carry order.
    /// </summary>
    public class WeaponSelectionInput : MonoBehaviour
    {
        [SerializeField] private WeaponCarrier carrier;
        [SerializeField] private WeaponSwitcher switcher;

        private ICharacterInput _input;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
        }

        private void Update()
        {
            if (carrier == null || switcher == null || switcher.DrivenExternally)
                return;

            int slot = _input.WeaponSlotPressed;
            if (slot > 0 && slot <= carrier.Carried.Count)
                switcher.Equip(carrier.Carried[slot - 1]);
            else if (_input.WeaponNextPressed)
                switcher.EquipNext();
            else if (_input.WeaponCycle != 0)
                switcher.EquipNext(_input.WeaponCycle);
        }
    }
}
