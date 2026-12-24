using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// A look for a gun's mesh (e.g. "Standard", "Desert", "Gold"): the material for each of the
    /// model's finish slots (see <see cref="WeaponModel"/>). Listed in a
    /// <see cref="WeaponFinishLibrary"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Effects/Finish", fileName = "Finish_")]
    public class WeaponFinish : ScriptableObject
    {
        [Tooltip("Finish material 0, 1, ... A model's finish slot names which one it takes; past the end, the last is used.")]
        [SerializeField] private List<Material> materials = new();

        public IReadOnlyList<Material> Materials => materials;

        /// <summary>Material <paramref name="index"/> (the last one when out of range), or null if empty.</summary>
        public Material Get(int index) => materials.Count == 0 ? null : materials[Mathf.Clamp(index, 0, materials.Count - 1)];
    }
}
