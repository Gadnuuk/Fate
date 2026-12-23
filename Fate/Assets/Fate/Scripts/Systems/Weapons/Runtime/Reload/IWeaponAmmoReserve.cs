namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Where reloads take rounds from. The weapon layer only knows magazines; reserve ammo (ammo
    /// types, pickups, limits) belongs to the game design layer, which supplies one of these to
    /// <see cref="WeaponReload.Reserve"/>. Until then the reserve is <see cref="InfiniteAmmoReserve"/>.
    /// </summary>
    public interface IWeaponAmmoReserve
    {
        /// <summary>How many rounds <paramref name="weapon"/> could take right now.</summary>
        int Available(WeaponInstance weapon);

        /// <summary>Removes up to <paramref name="wanted"/> rounds for <paramref name="weapon"/>; returns how many were given.</summary>
        int Take(WeaponInstance weapon, int wanted);
    }

    /// <summary>A reserve that never runs out.</summary>
    public sealed class InfiniteAmmoReserve : IWeaponAmmoReserve
    {
        public static readonly InfiniteAmmoReserve Instance = new();

        public int Available(WeaponInstance weapon) => int.MaxValue;
        public int Take(WeaponInstance weapon, int wanted) => wanted;
    }
}
