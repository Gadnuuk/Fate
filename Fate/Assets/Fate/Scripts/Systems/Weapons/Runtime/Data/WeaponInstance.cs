using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// One specific weapon: an archetype plus its own stats and the rounds in its magazine. This is
    /// what loot creates, an inventory holds and the character carries. For now every instance has
    /// its archetype's base stats; rolled stats and perks come with the game design layer.
    /// </summary>
    public sealed class WeaponInstance
    {
        private int _rounds;

        public WeaponArchetype Archetype { get; }

        /// <summary>This weapon's stats - start as the archetype's, can be changed by rolls.</summary>
        public WeaponStats Stats { get; }

        /// <summary>False when the magazine size is 0 or less: it never runs out or reloads.</summary>
        public bool UsesAmmo => Stats.magazineSize > 0;

        /// <summary>
        /// Rounds in the magazine. Kept on the weapon, so it survives being put away. Only the
        /// owner's copy is accurate - other players' copies of a character don't track ammo.
        /// </summary>
        public int Rounds
        {
            get => _rounds;
            set
            {
                int clamped = UsesAmmo ? Mathf.Clamp(value, 0, Stats.magazineSize) : 0;
                if (clamped == _rounds)
                    return;
                _rounds = clamped;
                RoundsChanged?.Invoke(this);
            }
        }

        /// <summary>True when the magazine has room and the weapon uses ammo.</summary>
        public bool CanTakeRounds => UsesAmmo && _rounds < Stats.magazineSize;

        /// <summary>Raised when <see cref="Rounds"/> changes (for the HUD).</summary>
        public event Action<WeaponInstance> RoundsChanged;

        private WeaponInstance(WeaponArchetype archetype, WeaponStats stats)
        {
            Archetype = archetype;
            Stats = stats;
            _rounds = UsesAmmo ? stats.magazineSize : 0;
        }

        /// <summary>A new weapon with a full magazine.</summary>
        public static WeaponInstance Create(WeaponArchetype archetype) =>
            archetype != null ? new WeaponInstance(archetype, archetype.BaseStats.Clone()) : null;

        /// <summary>
        /// Replaces this weapon's stats with a copy of <paramref name="source"/> (the recoil profile
        /// is shared, as with <see cref="WeaponStats.Clone"/>). For live tuning - the Character Creator
        /// pushes archetype edits to weapons already spawned. Rounds are kept (clamped).
        /// </summary>
        public void ApplyStats(WeaponStats source)
        {
            if (source == null)
                return;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), Stats);
            Stats.recoil = source.recoil;
            Rounds = _rounds;
        }

        public override string ToString() => Archetype != null ? Archetype.DisplayName : "(no archetype)";
    }
}
