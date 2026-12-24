using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// The list of grenades in the game, and how the network refers to them: by
    /// <see cref="GrenadeArchetype.Id"/>. A grenade is in the game because it's listed here, not
    /// because of which folder it lives in (Weapons/Grenades by convention).
    ///
    /// There is one catalog, at Resources/<see cref="ResourcePath"/>, so every peer resolves the
    /// same ids without a handshake. The Grenade Creator lists new grenades here.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Grenade Catalog", fileName = "GrenadeCatalog")]
    public class GrenadeCatalog : ScriptableObject
    {
        /// <summary>Where the one catalog asset lives, relative to a Resources folder.</summary>
        public const string ResourcePath = "Catalogs/GrenadeCatalog";

        [Tooltip("Every grenade in the game. Only listed grenades can be thrown over the network or handed out.")]
        [SerializeField] private List<GrenadeArchetype> grenades = new();

        private static GrenadeCatalog s_instance;
        private static Dictionary<string, GrenadeArchetype> s_byId;
        private static bool s_reportedMissing;

        public IReadOnlyList<GrenadeArchetype> Grenades => grenades;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_instance = null;
            s_byId = null;
            s_reportedMissing = false;
        }

        /// <summary>The catalog asset, or null (logged once) when there isn't one.</summary>
        public static GrenadeCatalog Instance
        {
            get
            {
                if (s_instance != null)
                    return s_instance;
                s_instance = Resources.Load<GrenadeCatalog>(ResourcePath);
                if (s_instance == null && !s_reportedMissing)
                {
                    s_reportedMissing = true;
                    Debug.LogError($"{nameof(GrenadeCatalog)}: no catalog at Resources/{ResourcePath} - no grenade can be found by id.");
                }

                return s_instance;
            }
        }

        /// <summary>The listed grenade with <paramref name="id"/>, or null.</summary>
        public static GrenadeArchetype Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;

            if (s_byId == null)
                Build();
            return s_byId.TryGetValue(id, out GrenadeArchetype archetype) ? archetype : null;
        }

        /// <summary>Whether <paramref name="archetype"/> is listed.</summary>
        public bool Contains(GrenadeArchetype archetype) => archetype != null && grenades.Contains(archetype);

        private static void Build()
        {
            s_byId = new Dictionary<string, GrenadeArchetype>();
            GrenadeCatalog catalog = Instance;
            if (catalog == null)
                return;

            foreach (GrenadeArchetype archetype in catalog.grenades)
            {
                if (archetype != null && !s_byId.TryAdd(archetype.Id, archetype))
                    Debug.LogWarning($"{nameof(GrenadeCatalog)}: duplicate grenade id '{archetype.Id}' - ignoring '{archetype.name}'. Ids must be unique.", archetype);
            }
        }

        // Edits to the list (inspector or tools) take effect on the next lookup.
        private void OnValidate() => s_byId = null;
    }
}
