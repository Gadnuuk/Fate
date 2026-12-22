using System.Collections.Generic;
using System.Linq;
using Fate.Systems.UIStyle;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Interface settings: the UI color palette. Offers every palette listed on
    /// <see cref="UIStyleSettings"/> and applies the choice by swapping the shared Panel Settings'
    /// theme, so every screen (including this window) restyles immediately.
    /// </summary>
    [CreateAssetMenu(fileName = "InterfaceSettings", menuName = "Fate/Settings/Interface Settings")]
    public class InterfaceSettingsCategory : SettingsCategory
    {
        [Tooltip("Lists the palettes players can choose from, the default, and the shared Panel Settings.")]
        [SerializeField] private UIStyleSettings styleSettings;

        private ChoiceSetting _palette;
        private List<UIPalette> _options = new();
        private ThemeStyleSheet _originalTheme;

        protected override void BuildItems(List<SettingItem> items)
        {
            _options = AvailablePalettes().ToList();

            // Remember the asset's theme so Shutdown can put it back - Panel Settings is a shared
            // asset, and in the editor a runtime edit to it would otherwise outlive Play mode.
            _originalTheme = styleSettings != null && styleSettings.panelSettings != null
                ? styleSettings.panelSettings.themeStyleSheet
                : null;

            _palette = new ChoiceSetting("palette", "Color Palette")
            {
                Description = "Colors used across every menu and overlay.",
                InteractableWhen = () => _options.Count > 1,
            };
            _palette.SetOptions(
                _options.Select(p => p.name).ToArray(),
                _options.Select(p => p.DisplayName).ToArray(),
                styleSettings != null && styleSettings.activePalette != null ? styleSettings.activePalette.name : null);

            items.Add(_palette);
        }

        public override void ApplyAll()
        {
            if (styleSettings == null)
                return;

            UIPalette selected = _options.FirstOrDefault(p => p.name == _palette.SelectedId) ?? styleSettings.activePalette;
            styleSettings.Apply(selected);
        }

        public override void Shutdown()
        {
            if (styleSettings != null && styleSettings.panelSettings != null && _originalTheme != null)
                styleSettings.panelSettings.themeStyleSheet = _originalTheme;
        }

        // The listed palettes, plus the default if it was left off the list; skips any whose theme hasn't been generated.
        private IEnumerable<UIPalette> AvailablePalettes()
        {
            if (styleSettings == null)
                return Enumerable.Empty<UIPalette>();

            IEnumerable<UIPalette> listed = styleSettings.palettes;
            if (styleSettings.activePalette != null && !styleSettings.palettes.Contains(styleSettings.activePalette))
                listed = listed.Prepend(styleSettings.activePalette);

            return listed.Where(p => p != null && p.Theme != null).Distinct();
        }
    }
}
