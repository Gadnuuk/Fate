using FishNet;
using FishNet.Managing.Timing;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Corner readout of frame rate and ping, shown per <see cref="AnalyticsSettingsCategory"/>.
    /// FPS is averaged over <see cref="sampleWindow"/> seconds so it's readable. Ping is FishNet's
    /// round-trip time to the server, shown only while connected as a client.
    ///
    /// Lives on the SettingsUI object and draws into its document's "stats-overlay" element, which
    /// sits outside the settings window so it stays visible whether or not settings are open.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class StatsOverlay : MonoBehaviour
    {
        [Tooltip("Seconds of frames averaged into each FPS reading.")]
        [SerializeField] private float sampleWindow = 0.5f;

        private VisualElement _overlay;
        private Label _fpsLabel;
        private Label _pingLabel;

        private int _frames;
        private float _elapsed;

        private void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _overlay = root.Q("stats-overlay");
            _fpsLabel = root.Q<Label>("stats-fps");
            _pingLabel = root.Q<Label>("stats-ping");
        }

        private void Update()
        {
            if (_overlay == null)
                return;

            AnalyticsSettingsCategory analytics = SettingsManager.Instance.Get<AnalyticsSettingsCategory>();
            bool showFps = analytics != null && analytics.ShowFps;
            bool showPing = analytics != null && analytics.ShowPing;

            SetVisible(_overlay, showFps || showPing);
            SetVisible(_fpsLabel, showFps);
            SetVisible(_pingLabel, showPing);

            if (showFps)
                UpdateFps();

            if (showPing)
                _pingLabel.text = PingText();
        }

        private void UpdateFps()
        {
            _frames++;
            _elapsed += Time.unscaledDeltaTime;
            if (_elapsed < sampleWindow)
                return;

            float fps = _frames / _elapsed;
            _fpsLabel.text = $"{fps:0} FPS  ({1000f / fps:0.0} ms)";
            _frames = 0;
            _elapsed = 0f;
        }

        private static string PingText()
        {
            if (!InstanceFinder.IsClientStarted)
                return "Ping: -";
            if (InstanceFinder.IsServerStarted)
                return "Ping: host";

            TimeManager timeManager = InstanceFinder.TimeManager;
            return timeManager != null ? $"Ping: {timeManager.RoundTripTime} ms" : "Ping: -";
        }

        private static void SetVisible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
