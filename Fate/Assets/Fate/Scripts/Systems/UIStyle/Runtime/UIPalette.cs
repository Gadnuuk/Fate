using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Fate.Systems.UIStyle
{
    /// <summary>
    /// A named set of UI colors (plus a few shape/typography tokens) that every UI Toolkit screen
    /// reads through USS variables such as <c>var(--fate-primary)</c>.
    ///
    /// In the editor, every palette is written out to its own generated stylesheet plus a theme
    /// (<see cref="Theme"/>) that layers it under the shared Fate look - so editing a field here
    /// restyles every screen, live in Play mode and in UI Builder. At runtime, switching palettes
    /// is just pointing the Panel Settings at a different <see cref="Theme"/> (see
    /// <see cref="UIStyleSettings.Apply"/>).
    ///
    /// Stylesheets should only ever reference the variables, never hard-coded colors. Each color
    /// role also gets a <c>-soft</c> and <c>-muted</c> variant (same color at
    /// <see cref="softAlpha"/> / <see cref="mutedAlpha"/>) for fills and hover tints.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/UI/Palette", fileName = "UIPalette")]
    public sealed class UIPalette : ScriptableObject
    {
        [Tooltip("Name shown to players in the settings menu.")]
        [SerializeField] private string displayName = "Palette";

        [Tooltip("Generated from this palette by the editor - do not assign by hand.")]
        [SerializeField] private ThemeStyleSheet theme;

        [Header("Backgrounds")]
        [Tooltip("Opaque full-screen backdrop (settings window, controller config).")]
        public Color background = new Color32(13, 2, 33, 255);

        [Tooltip("Translucent dim laid over gameplay or the menu scene behind a modal.")]
        public Color backdrop = new Color32(13, 2, 33, 166);

        [Tooltip("Panels and columns that sit on top of the backdrop.")]
        public Color surface = new Color32(27, 11, 58, 235);

        [Tooltip("Controls on a panel: buttons, input fields, list rows.")]
        public Color surfaceRaised = new Color32(42, 20, 88, 255);

        [Header("Accents")]
        [Tooltip("Focus / selection and titles. The palette's signature color.")]
        public Color primary = new Color32(255, 113, 206, 255);

        [Tooltip("Hover and secondary highlights.")]
        public Color secondary = new Color32(1, 205, 254, 255);

        [Tooltip("Section headers, panel trims and quiet decoration.")]
        public Color tertiary = new Color32(185, 103, 255, 255);

        [Header("Text")]
        public Color text = new Color32(245, 233, 255, 255);
        public Color textMuted = new Color32(165, 143, 201, 255);
        public Color textDisabled = new Color32(107, 90, 138, 255);

        [Header("Status")]
        public Color success = new Color32(5, 255, 161, 255);
        public Color warning = new Color32(255, 251, 150, 255);
        public Color danger = new Color32(255, 75, 110, 255);

        [Header("Lines")]
        [Tooltip("Resting border on panels and controls.")]
        public Color border = new Color32(185, 103, 255, 90);

        [Header("Derived Variants")]
        [Tooltip("Alpha of every --fate-<color>-soft variable (selection fills, subtle tints).")]
        [Range(0f, 1f)] public float softAlpha = 0.18f;

        [Tooltip("Alpha of every --fate-<color>-muted variable (hover borders, pressed fills).")]
        [Range(0f, 1f)] public float mutedAlpha = 0.55f;

        [Header("Shape")]
        [Min(0f)] public float cornerRadius = 0f;
        [Tooltip("Border width on buttons and selectable rows. Kept constant across states so focus never shifts layout.")]
        [Min(0f)] public float borderWidth = 2f;

        [Header("Typography")]
        [Tooltip("Optional font applied to every screen. Leave empty to use the default font.")]
        public FontAsset font;

        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;

        /// <summary>The generated theme (default controls + this palette + the Fate look) to put on a Panel Settings.</summary>
        public ThemeStyleSheet Theme => theme;

#if UNITY_EDITOR
        /// <summary>Editor-only: set by the generator after it writes this palette's theme.</summary>
        public void EditorSetTheme(ThemeStyleSheet generated) => theme = generated;
#endif

        /// <summary>Every color role paired with its USS variable suffix (<c>--fate-{name}</c>).</summary>
        public IEnumerable<(string name, Color color)> ColorRoles()
        {
            yield return ("background", background);
            yield return ("backdrop", backdrop);
            yield return ("surface", surface);
            yield return ("surface-raised", surfaceRaised);
            yield return ("primary", primary);
            yield return ("secondary", secondary);
            yield return ("tertiary", tertiary);
            yield return ("text", text);
            yield return ("text-muted", textMuted);
            yield return ("text-disabled", textDisabled);
            yield return ("success", success);
            yield return ("warning", warning);
            yield return ("danger", danger);
            yield return ("border", border);
        }

#if UNITY_EDITOR
        /// <summary>Editor-only: raised whenever a palette is edited so the stylesheet can be regenerated.</summary>
        public static event Action<UIPalette> Changed;

        private void OnValidate() => Changed?.Invoke(this);
#endif
    }
}
