using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// The list of weapon types in the game, and how the network refers to them: by
    /// <see cref="WeaponArchetype.Id"/>. A weapon type is in the game because it's listed here,
    /// not because of which folder it lives in - like <see cref="Fate.Systems.Content.ContentCatalog"/>
    /// for maps. The types themselves live anywhere (Weapons/Types by convention).
    ///
    /// There is one catalog, at Resources/<see cref="ResourcePath"/>, so every peer resolves the
    /// same ids without a handshake. The Weapon Creator lists new weapon types here.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Weapon Catalog", fileName = "WeaponCatalog")]
    public class WeaponCatalog : ScriptableObject
    {
        /// <summary>Where the one catalog asset lives, relative to a Resources folder.</summary>
        public const string ResourcePath = "Catalogs/WeaponCatalog";

        [Tooltip("Every weapon type in the game. Only listed types can be carried, synced over the network or handed out - a test gun stays out until it's added.")]
        [SerializeField] private List<WeaponArchetype> weapons = new();

        private static WeaponCatalog s_instance;
        private static Dictionary<string, WeaponArchetype> s_byId;
        private static bool s_reportedMissing;

        public IReadOnlyList<WeaponArchetype> Weapons => weapons;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_instance = null;
            s_byId = null;
            s_reportedMissing = false;
        }

        /// <summary>The catalog asset, or null (logged once) when there isn't one.</summary>
        public static WeaponCatalog Instance
        {
            get
            {
                if (s_instance != null)
                    return s_instance;
                s_instance = Resources.Load<WeaponCatalog>(ResourcePath);
                if (s_instance == null && !s_reportedMissing)
                {
                    s_reportedMissing = true;
                    Debug.LogError($"{nameof(WeaponCatalog)}: no catalog at Resources/{ResourcePath} - no weapon can be found by id.");
                }

                return s_instance;
            }
        }

        /// <summary>The listed weapon type with <paramref name="id"/>, or null.</summary>
        public static WeaponArchetype Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            if (s_byId == null)
                Build();
            return s_byId.TryGetValue(id, out WeaponArchetype archetype) ? archetype : null;
        }

        /// <summary>Whether <paramref name="archetype"/> is listed.</summary>
        public bool Contains(WeaponArchetype archetype) => archetype != null && weapons.Contains(archetype);

        private static void Build()
        {
            s_byId = new Dictionary<string, WeaponArchetype>();
            WeaponCatalog catalog = Instance;
            if (catalog == null)
                return;

            foreach (WeaponArchetype archetype in catalog.weapons)
            {
                if (archetype != null && !s_byId.TryAdd(archetype.Id, archetype))
                    Debug.LogWarning($"{nameof(WeaponCatalog)}: duplicate weapon id '{archetype.Id}' - ignoring '{archetype.name}'. Ids must be unique.", archetype);
            }
        }

        // Edits to the list (inspector or tools) take effect on the next lookup.
        private void OnValidate() => s_byId = null;
    }
}
