using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Finds weapon archetypes by id - how the network refers to weapons. Sourced from every
    /// <see cref="WeaponArchetype"/> under Resources/<see cref="ResourcesFolder"/> (any subfolder).
    /// </summary>
    public static class WeaponCatalog
    {
        public const string ResourcesFolder = "Weapons";

        private static Dictionary<string, WeaponArchetype> _byId;

        public static WeaponArchetype Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            Load();
            return _byId.TryGetValue(id, out WeaponArchetype archetype) ? archetype : null;
        }

        private static void Load()
        {
            if (_byId != null)
                return;

            _byId = new Dictionary<string, WeaponArchetype>();
            foreach (WeaponArchetype archetype in Resources.LoadAll<WeaponArchetype>(ResourcesFolder))
            {
                if (!_byId.TryAdd(archetype.Id, archetype))
                    Debug.LogWarning($"{nameof(WeaponCatalog)}: duplicate weapon id '{archetype.Id}' - ignoring '{archetype.name}'. Ids must be unique.", archetype);
            }
        }
    }
}
