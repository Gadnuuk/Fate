using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Content
{
    /// <summary>
    /// The single list of gameplay <see cref="ContentBundle"/>s players can pick (e.g. the lobby's
    /// map dropdown), in display order. A bundle is playable because it is listed here, not
    /// because of which folder it lives in.
    ///
    /// Frontend bundles (main menu, lobby) are deliberately not listed - they are referenced
    /// directly by the controllers that load them.
    /// </summary>
    [CreateAssetMenu(fileName = "ContentCatalog", menuName = "Fate/Content/Content Catalog")]
    public class ContentCatalog : ScriptableObject
    {
        [Tooltip("Gameplay bundles selectable from the lobby, in display order.")]
        [SerializeField] private List<ContentBundle> playableBundles = new();

        public IReadOnlyList<ContentBundle> PlayableBundles => playableBundles;
    }
}
