using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.UIStyle.EditorTools
{
    /// <summary>
    /// Turns each <see cref="UIPalette"/> into two generated files in <see cref="GeneratedFolder"/>:
    /// <list type="bullet">
    /// <item><c>Palette_&lt;name&gt;.uss</c> - the palette's colors as <c>--fate-*</c> USS variables.</item>
    /// <item><c>Theme_&lt;name&gt;.tss</c> - Unity's default theme + that palette + <c>FateCommon.uss</c>.</item>
    /// </list>
    /// The theme is stored on the palette (<see cref="UIPalette.Theme"/>) so runtime code can swap
    /// to it. The <see cref="UIStyleSettings.activePalette"/>'s theme is kept on the shared Panel
    /// Settings outside Play mode.
    ///
    /// Runs automatically when a palette or the style settings are edited; files are only rewritten
    /// when their contents change.
    /// </summary>
    [InitializeOnLoad]
    public static class UIPaletteGenerator
    {
        public const string GeneratedFolder = "Assets/Fate/Scripts/Systems/UIStyle/UI/Generated";
        public const string CommonStylesheetPath = "Assets/Fate/Scripts/Systems/UIStyle/UI/FateCommon.uss";

        private static readonly HashSet<UIPalette> Pending = new();
        private static bool _applyPending;
        private static bool _scheduled;

        static UIPaletteGenerator()
        {
            UIPalette.Changed += palette =>
            {
                Pending.Add(palette);
                Schedule();
            };
            UIStyleSettings.Changed += settings =>
            {
                foreach (UIPalette palette in settings.palettes.Append(settings.activePalette))
                    if (palette != null)
                        Pending.Add(palette);

                _applyPending = true;
                Schedule();
            };
            EditorApplication.playModeStateChanged += state =>
            {
                // Runtime may have swapped the shared theme to the player's choice - put the default back.
                if (state == PlayModeStateChange.EnteredEditMode)
                    ApplyActivePalette();
            };
        }

        // OnValidate runs mid-serialization, where writing/importing assets is unsafe - defer it.
        private static void Schedule()
        {
            if (_scheduled)
                return;

            _scheduled = true;
            EditorApplication.delayCall += () =>
            {
                _scheduled = false;

                var palettes = Pending.Where(p => p != null).ToList();
                Pending.Clear();
                foreach (UIPalette palette in palettes)
                    Generate(palette);

                if (_applyPending || palettes.Count > 0)
                {
                    _applyPending = false;
                    ApplyActivePalette();
                }
            };
        }

        [MenuItem("Fate/UI Style/Regenerate All Palette Themes", priority = 92)]
        public static void RegenerateAll()
        {
            foreach (UIPalette palette in FindAll<UIPalette>())
                Generate(palette);

            ApplyActivePalette();
        }

        /// <summary>Writes (if changed) and imports the palette's stylesheet and theme, and links the theme onto the palette.</summary>
        public static void Generate(UIPalette palette)
        {
            string name = palette.name;
            string ussPath = $"{GeneratedFolder}/Palette_{name}.uss";
            string tssPath = $"{GeneratedFolder}/Theme_{name}.tss";

            bool ussWritten = WriteIfChanged(ussPath, BuildUss(palette));
            bool tssWritten = WriteIfChanged(tssPath, BuildTss(palette));

            // The theme imports the stylesheet, so it must be imported first.
            if (ussWritten)
                AssetDatabase.ImportAsset(ussPath, ImportAssetOptions.ForceSynchronousImport);
            if (tssWritten)
                AssetDatabase.ImportAsset(tssPath, ImportAssetOptions.ForceSynchronousImport);

            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(tssPath);
            if (theme != null && palette.Theme != theme)
            {
                palette.EditorSetTheme(theme);
                EditorUtility.SetDirty(palette);
                AssetDatabase.SaveAssetIfDirty(palette);
            }
        }

        /// <summary>Puts the default palette's theme on the shared Panel Settings (edit mode only).</summary>
        public static void ApplyActivePalette()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            UIStyleSettings settings = FindSettings();
            if (settings == null || settings.panelSettings == null || settings.activePalette == null)
                return;

            if (settings.activePalette.Theme == null)
                Generate(settings.activePalette);

            if (settings.panelSettings.themeStyleSheet == settings.activePalette.Theme)
                return;

            settings.Apply(settings.activePalette);
            EditorUtility.SetDirty(settings.panelSettings);
            AssetDatabase.SaveAssetIfDirty(settings.panelSettings);
        }

        public static UIStyleSettings FindSettings() => FindAll<UIStyleSettings>().FirstOrDefault();

        private static IEnumerable<T> FindAll<T>() where T : Object
        {
            return AssetDatabase.FindAssets($"t:{typeof(T).Name}")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<T>)
                .Where(asset => asset != null);
        }

        private static bool WriteIfChanged(string assetPath, string contents)
        {
            string fullPath = Path.GetFullPath(assetPath);
            if (File.Exists(fullPath) && File.ReadAllText(fullPath) == contents)
                return false;

            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, contents);
            return true;
        }

        public static string BuildTss(UIPalette palette)
        {
            return "/* GENERATED from the UIPalette \"" + palette.name + "\" by UIPaletteGenerator - do not edit by hand.\n"
                 + "   Unity's default control styles, then the palette variables, then the Fate look that uses them. */\n"
                 + "@import url(\"unity-theme://default\");\n"
                 + "@import url(\"Palette_" + palette.name + ".uss\");\n"
                 + "@import url(\"/" + CommonStylesheetPath + "\");\n";
        }

        public static string BuildUss(UIPalette palette)
        {
            var sb = new StringBuilder();
            sb.Append("/* GENERATED from the UIPalette \"").Append(palette.name)
              .Append("\" by UIPaletteGenerator - do not edit by hand.\n")
              .Append("   Change colors on the palette asset (Fate > UI Style > All Palettes). */\n\n");

            sb.Append(":root {\n");

            foreach ((string name, Color color) in palette.ColorRoles())
            {
                AppendVar(sb, name, color);
                AppendVar(sb, name + "-soft", WithAlpha(color, palette.softAlpha));
                AppendVar(sb, name + "-muted", WithAlpha(color, palette.mutedAlpha));
            }

            sb.Append('\n');
            sb.Append("    --fate-radius: ").Append(Px(palette.cornerRadius)).Append(";\n");
            sb.Append("    --fate-border-width: ").Append(Px(palette.borderWidth)).Append(";\n");

            if (palette.font != null)
            {
                string fontPath = AssetDatabase.GetAssetPath(palette.font);
                sb.Append("\n    -unity-font-definition: url(\"/").Append(fontPath).Append("\");\n");
            }

            sb.Append("}\n");
            return sb.ToString();
        }

        // Applies the soft/muted alpha on top of the color's own alpha, so a translucent role stays proportionally translucent.
        private static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, color.a * alpha);

        private static void AppendVar(StringBuilder sb, string name, Color color)
        {
            Color32 c = color;
            sb.Append("    --fate-").Append(name).Append(": rgba(")
              .Append(c.r).Append(", ").Append(c.g).Append(", ").Append(c.b).Append(", ")
              .Append(color.a.ToString("0.###", CultureInfo.InvariantCulture)).Append(");\n");
        }

        private static string Px(float value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "px";
    }
}
