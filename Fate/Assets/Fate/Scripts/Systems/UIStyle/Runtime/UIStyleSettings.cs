using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.UIStyle
{
    /// <summary>
    /// Project-wide UI style setup: which palettes exist for players to pick from, which one is
    /// the default, and the Panel Settings every UIDocument shares (whose theme is what actually
    /// changes when the palette does). Open it from the Fate &gt; UI Style menu.
    ///
    /// In the editor, <see cref="activePalette"/> is what you see outside Play mode. At runtime the
    /// player's choice (Settings &gt; Interface) overrides it.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/UI/Style Settings", fileName = "UIStyleSettings")]
    public sealed class UIStyleSettings : ScriptableObject
    {
        [Tooltip("Default palette: used in the editor and by players who haven't picked one.")]
        public UIPalette activePalette;

        [Tooltip("Palettes offered to players in Settings > Interface, in display order.")]
        public List<UIPalette> palettes = new();

        [Tooltip("The Panel Settings shared by every UIDocument. Its theme is swapped to restyle the UI.")]
        public PanelSettings panelSettings;

        /// <summary>Points the shared Panel Settings at <paramref name="palette"/>'s generated theme.</summary>
        public void Apply(UIPalette palette)
        {
            if (panelSettings == null || palette == null || palette.Theme == null)
                return;

            if (panelSettings.themeStyleSheet != palette.Theme)
                panelSettings.themeStyleSheet = palette.Theme;
        }

#if UNITY_EDITOR
        /// <summary>Editor-only: raised when these settings are edited.</summary>
        public static event Action<UIStyleSettings> Changed;

        private void OnValidate() => Changed?.Invoke(this);
#endif
    }
}
