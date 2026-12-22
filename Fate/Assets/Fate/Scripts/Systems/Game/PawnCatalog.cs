using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Every pawn a player can pick in the lobby, keyed by a stable string id that travels over
    /// the wire (see <see cref="Fate.Systems.Lobby.LocalPlayerEntry.PawnId"/>) and is saved on the
    /// player's profile.
    ///
    /// Currently sourced from prefabs under <c>Resources/Pawns</c> (any subfolder). Only prefabs
    /// with both a <see cref="NetworkObject"/> and a <see cref="PawnNetworkBridge"/> are listed -
    /// anything else can't be spawned by <see cref="GameModeBase"/> - and only while their
    /// <see cref="Pawn.ListedInCatalog"/> is on (toggled from Fate > Pawns). The id is the prefab name, so
    /// pawn prefab names must be unique across the folder. Callers only ever see ids and
    /// <see cref="Entry"/>s, so the backing source (Resources, Addressables, a ScriptableObject
    /// list...) can change later without touching the lobby or the GameMode.
    ///
    /// Loaded lazily on first access, identically on every peer, so the server can resolve an id a
    /// client sent without any extra handshake.
    /// </summary>
    public static class PawnCatalog
    {
        public const string ResourcesFolder = "Pawns";

        public readonly struct Entry
        {
            public readonly string Id;
            public readonly string DisplayName;
            public readonly NetworkObject Prefab;

            public Entry(string id, string displayName, NetworkObject prefab)
            {
                Id = id;
                DisplayName = displayName;
                Prefab = prefab;
            }
        }

        private static List<Entry> _entries;
        private static Dictionary<string, Entry> _byId;

        /// <summary>Every selectable pawn, sorted by display name.</summary>
        public static IReadOnlyList<Entry> All
        {
            get
            {
                EnsureLoaded();
                return _entries;
            }
        }

        /// <summary>Looks up a pawn by id. False for null/empty or unknown ids.</summary>
        public static bool TryGet(string id, out Entry entry)
        {
            EnsureLoaded();
            entry = default;
            return !string.IsNullOrEmpty(id) && _byId.TryGetValue(id, out entry);
        }

        /// <summary>Index of <paramref name="id"/> in <see cref="All"/>, or -1.</summary>
        public static int IndexOf(string id)
        {
            EnsureLoaded();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id == id)
                    return i;
            }

            return -1;
        }

        private static void EnsureLoaded()
        {
            if (_entries != null)
                return;

            _entries = new List<Entry>();
            _byId = new Dictionary<string, Entry>();

            foreach (NetworkObject prefab in Resources.LoadAll<NetworkObject>(ResourcesFolder))
            {
                if (prefab.GetComponent<PawnNetworkBridge>() == null)
                    continue; // e.g. a networked prop that happens to live here - not a pawn

                var pawn = prefab.GetComponent<Pawn>(); // always present - PawnNetworkBridge requires it
                if (pawn != null && !pawn.ListedInCatalog)
                    continue;

                string id = prefab.name;
                if (_byId.ContainsKey(id))
                {
                    Debug.LogWarning($"{nameof(PawnCatalog)}: duplicate pawn prefab name '{id}' under Resources/{ResourcesFolder} - ignoring the second one. Pawn prefab names must be unique.", prefab);
                    continue;
                }

                var entry = new Entry(id, GetDisplayName(pawn, id), prefab);
                _byId.Add(id, entry);
                _entries.Add(entry);
            }

            _entries.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));

            if (_entries.Count == 0)
                Debug.LogWarning($"{nameof(PawnCatalog)}: no spawnable pawn prefabs (NetworkObject + {nameof(PawnNetworkBridge)}) found under Resources/{ResourcesFolder}.");
        }

        /// <summary>The name shown for a pawn in UI: its <see cref="Pawn.DisplayName"/>, else one derived from the prefab name.</summary>
        public static string GetDisplayName(Pawn pawn, string prefabName) =>
            pawn != null && !string.IsNullOrWhiteSpace(pawn.DisplayName) ? pawn.DisplayName.Trim() : ToDisplayName(prefabName);

        /// <summary>Fallback display name derived from a prefab name (drops " Variant", underscores to spaces).</summary>
        public static string ToDisplayName(string prefabName)
        {
            const string variantSuffix = " Variant";
            string name = prefabName.EndsWith(variantSuffix)
                ? prefabName.Substring(0, prefabName.Length - variantSuffix.Length)
                : prefabName;
            return name.Replace('_', ' ');
        }

#if UNITY_EDITOR
        // Survive "Enter Play Mode Options" with domain reload disabled - otherwise prefabs
        // added/removed between play sessions wouldn't show up.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _entries = null;
            _byId = null;
        }
#endif
    }
}
