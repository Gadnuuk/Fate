using UnityEngine;

namespace Fate.Systems.Version
{
    /// <summary>
    /// The version string shown on the title screen and main menu, e.g. "v0.1.25 (b9466218)".
    /// The text comes from Resources/BuildVersion.txt, which the editor-only BuildVersionGenerator
    /// rewrites from git (PlayerSettings.bundleVersion + commit count + short hash) on script
    /// reload, entering play mode, and before every player build. That file is gitignored: if it
    /// were committed it would always describe the commit before the one that contains it.
    /// </summary>
    public static class BuildVersion
    {
        public const string ResourcePath = "BuildVersion";

        private static string _text;

        public static string Text
        {
            get
            {
                if (_text != null)
                    return _text;

                var asset = Resources.Load<TextAsset>(ResourcePath);
                _text = asset != null && !string.IsNullOrWhiteSpace(asset.text)
                    ? asset.text.Trim()
                    : $"v{Application.version}";
                return _text;
            }
        }
    }
}
