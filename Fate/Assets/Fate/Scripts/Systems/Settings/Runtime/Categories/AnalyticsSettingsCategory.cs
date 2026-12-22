using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Settings
{
    /// <summary>Performance readouts drawn by <see cref="StatsOverlay"/>: frame rate and network ping.</summary>
    [CreateAssetMenu(fileName = "AnalyticsSettings", menuName = "Fate/Settings/Analytics Settings")]
    public class AnalyticsSettingsCategory : SettingsCategory
    {
        private ToggleSetting _showFps;
        private ToggleSetting _showPing;

        public bool ShowFps { get; private set; }
        public bool ShowPing { get; private set; }

        protected override void BuildItems(List<SettingItem> items)
        {
            _showFps = new ToggleSetting("showFps", "Show FPS", false)
            {
                Description = "Shows frames per second in the corner of the screen.",
            };
            _showPing = new ToggleSetting("showPing", "Show Ping", false)
            {
                Description = "Shows the round-trip time to the host while connected to a game.",
            };

            items.Add(_showFps);
            items.Add(_showPing);
        }

        public override void ApplyAll()
        {
            ShowFps = _showFps.Value;
            ShowPing = _showPing.Value;
        }
    }
}
