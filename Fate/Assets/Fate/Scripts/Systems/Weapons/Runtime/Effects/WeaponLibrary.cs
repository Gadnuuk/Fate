using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A curated list of weapon sounds, effects or finishes. Weapon setups (the Weapon Creator,
    /// audio and VFX profiles, weapon types) pick from the entries of every library of that kind in the
    /// project, rather than from any asset.
    /// </summary>
    public abstract class WeaponLibrary : ScriptableObject
    {
        public abstract Type EntryType { get; }
        public abstract IEnumerable<Object> EntryObjects { get; }
    }

    public abstract class WeaponLibrary<T> : WeaponLibrary where T : Object
    {
        [SerializeField] private List<T> entries = new();

        public IReadOnlyList<T> Entries => entries;
        public override Type EntryType => typeof(T);

        public override IEnumerable<Object> EntryObjects
        {
            get
            {
                foreach (T entry in entries)
                {
                    if (entry != null)
                        yield return entry;
                }
            }
        }
    }
}
