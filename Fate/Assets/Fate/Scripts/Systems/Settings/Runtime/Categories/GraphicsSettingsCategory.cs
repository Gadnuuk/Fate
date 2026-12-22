using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Display and rendering settings. <b>Quality</b> picks a Unity quality level as a starting
    /// point: choosing one resets the finer rows below it (render scale, anti-aliasing, shadow
    /// distance, texture quality) to that level's values, which the player can then adjust.
    ///
    /// Render scale, MSAA and shadow distance live on the active URP asset, which is shared - in
    /// the editor its original values are put back on <see cref="Shutdown"/> so play-mode tweaks
    /// never get saved into the asset.
    /// </summary>
    [CreateAssetMenu(fileName = "GraphicsSettings", menuName = "Fate/Settings/Graphics Settings")]
    public class GraphicsSettingsCategory : SettingsCategory
    {
        private static readonly int[] FrameRateOptions = { 30, 60, 120, 144, 165, 240, -1 };
        private static readonly int[] MsaaOptions = { 1, 2, 4, 8 };
        private static readonly string[] TextureQualityLabels = { "High", "Medium", "Low" };

        private ChoiceSetting _quality;
        private ChoiceSetting _displayMode;
        private ChoiceSetting _resolution;
        private ToggleSetting _vSync;
        private ChoiceSetting _frameRate;
        private SliderSetting _renderScale;
        private ChoiceSetting _antiAliasing;
        private SliderSetting _shadowDistance;
        private ChoiceSetting _textureQuality;

        // Original values of every URP asset this page has touched, restored in the editor on Shutdown.
        private readonly Dictionary<UniversalRenderPipelineAsset, PipelineSnapshot> _originals = new();

        // Per quality level: the authored vSyncCount / texture mip limit (both stored per level, and
        // written into the project's QualitySettings if left changed in the editor), plus the level active at boot.
        private readonly Dictionary<int, (int VSync, int MipLimit)> _qualityOriginals = new();
        private int _bootQualityLevel;

        private struct PipelineSnapshot
        {
            public float RenderScale;
            public int Msaa;
            public float ShadowDistance;
        }

        protected override void BuildItems(List<SettingItem> items)
        {
            _originals.Clear();
            _qualityOriginals.Clear();
            _bootQualityLevel = QualitySettings.GetQualityLevel();

            _quality = new ChoiceSetting("quality", "Quality")
            {
                Description = "Overall graphics preset. Changing it resets the detailed settings below to the preset's values.",
            };
            string[] qualityNames = QualitySettings.names;
            _quality.SetOptions(qualityNames, qualityNames, qualityNames[QualitySettings.GetQualityLevel()]);

            _displayMode = new ChoiceSetting("displayMode", "Display Mode")
            {
                Description = "Fullscreen takes over the display; borderless is a fullscreen window that's quicker to alt-tab from.",
            };
            _displayMode.SetOptions(
                new[] { nameof(FullScreenMode.ExclusiveFullScreen), nameof(FullScreenMode.FullScreenWindow), nameof(FullScreenMode.Windowed) },
                new[] { "Fullscreen", "Borderless", "Windowed" },
                nameof(FullScreenMode.FullScreenWindow));

            _resolution = new ChoiceSetting("resolution", "Resolution")
            {
                Description = "Size of the game window or fullscreen image.",
            };
            BuildResolutionOptions();

            _vSync = new ToggleSetting("vsync", "V-Sync", true)
            {
                Description = "Matches the frame rate to the display's refresh rate to stop tearing. Adds a little input latency.",
            };

            _frameRate = new ChoiceSetting("frameRate", "Frame Rate Limit")
            {
                Description = "Caps the frame rate when V-Sync is off.",
                InteractableWhen = () => !_vSync.Value,
            };
            _frameRate.SetOptions(
                FrameRateOptions.Select(fps => fps.ToString()).ToArray(),
                FrameRateOptions.Select(fps => fps < 0 ? "Unlimited" : $"{fps} FPS").ToArray(),
                "-1");

            PipelineSnapshot preset = CurrentPreset();

            _renderScale = new SliderSetting("renderScale", "Render Scale", preset.RenderScale, 0.5f, 2f, 0.05f)
            {
                Description = "Resolution the 3D scene renders at, relative to the screen. Lower is faster; higher is sharper.",
                Format = value => $"{Mathf.RoundToInt(value * 100f)}%",
            };

            _antiAliasing = new ChoiceSetting("msaa", "Anti-Aliasing")
            {
                Description = "Smooths jagged edges (MSAA). Higher costs more performance.",
            };
            _antiAliasing.SetOptions(
                MsaaOptions.Select(samples => samples.ToString()).ToArray(),
                MsaaOptions.Select(samples => samples == 1 ? "Off" : $"{samples}x MSAA").ToArray(),
                preset.Msaa.ToString());

            _shadowDistance = new SliderSetting("shadowDistance", "Shadow Distance", preset.ShadowDistance, 0f, 200f, 5f)
            {
                Description = "How far away shadows are drawn. Lower is faster.",
                Format = value => value <= 0f ? "Off" : $"{value:0} m",
            };

            _textureQuality = new ChoiceSetting("textureQuality", "Texture Quality")
            {
                Description = "Texture resolution. Lower saves video memory.",
            };
            _textureQuality.SetOptions(new[] { "0", "1", "2" }, TextureQualityLabels, QualitySettings.globalTextureMipmapLimit.ToString());

            items.Add(new HeaderSetting("Display"));
            items.Add(_displayMode);
            items.Add(_resolution);
            items.Add(_vSync);
            items.Add(_frameRate);
            items.Add(new HeaderSetting("Quality"));
            items.Add(_quality);
            items.Add(_renderScale);
            items.Add(_antiAliasing);
            items.Add(_shadowDistance);
            items.Add(_textureQuality);
        }

        private void BuildResolutionOptions()
        {
            List<(int Width, int Height)> sizes = Screen.resolutions
                .Select(resolution => (resolution.width, resolution.height))
                .Distinct()
                .OrderBy(size => size.width * size.height)
                .ToList();

            if (sizes.Count == 0)
                sizes.Add((Screen.width, Screen.height));

            (int Width, int Height) native = (Display.main.systemWidth, Display.main.systemHeight);
            if (!sizes.Contains(native))
                native = sizes[^1];

            string[] ids = sizes.Select(size => $"{size.Width}x{size.Height}").ToArray();
            string[] labels = sizes.Select(size => $"{size.Width} x {size.Height}").ToArray();
            _resolution.SetOptions(ids, labels, $"{native.Width}x{native.Height}");
        }

        protected override void OnItemChanged(SettingItem item)
        {
            if (item == _quality)
            {
                ApplyQualityLevel();
                SyncDetailRowsToPreset();
            }

            ApplyAll();
        }

        public override void ApplyAll()
        {
            ApplyQualityLevel();
            ApplyDisplay();

            int level = QualitySettings.GetQualityLevel();
            if (!_qualityOriginals.ContainsKey(level))
                _qualityOriginals[level] = (QualitySettings.vSyncCount, QualitySettings.globalTextureMipmapLimit);

            QualitySettings.vSyncCount = _vSync.Value ? 1 : 0;
            Application.targetFrameRate = _vSync.Value ? -1 : int.Parse(_frameRate.SelectedId ?? "-1");
            QualitySettings.globalTextureMipmapLimit = int.Parse(_textureQuality.SelectedId ?? "0");

            UniversalRenderPipelineAsset pipeline = ActivePipeline();
            if (pipeline != null)
            {
                Snapshot(pipeline);
                pipeline.renderScale = _renderScale.Value;
                pipeline.msaaSampleCount = int.Parse(_antiAliasing.SelectedId ?? "1");
                pipeline.shadowDistance = _shadowDistance.Value;
            }
        }

        private void ApplyQualityLevel()
        {
            int level = _quality.Value;
            if (level != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(level, applyExpensiveChanges: true);
        }

        private void ApplyDisplay()
        {
            if (Application.isEditor)
                return; // resizing the Game view from code isn't supported

            FullScreenMode mode = System.Enum.TryParse(_displayMode.SelectedId, out FullScreenMode parsed) ? parsed : FullScreenMode.FullScreenWindow;
            string[] size = (_resolution.SelectedId ?? $"{Screen.width}x{Screen.height}").Split('x');
            int width = int.Parse(size[0]);
            int height = int.Parse(size[1]);

            if (Screen.width != width || Screen.height != height || Screen.fullScreenMode != mode)
                Screen.SetResolution(width, height, mode);
        }

        // After a quality-level change: show that level's own values in the detail rows.
        private void SyncDetailRowsToPreset()
        {
            PipelineSnapshot preset = CurrentPreset();
            int mipLimit = _qualityOriginals.TryGetValue(QualitySettings.GetQualityLevel(), out var authored)
                ? authored.MipLimit
                : QualitySettings.globalTextureMipmapLimit;

            _renderScale.SetValueWithoutNotify(preset.RenderScale);
            _antiAliasing.SetValueWithoutNotify(System.Math.Max(0, _antiAliasing.IndexOf(preset.Msaa.ToString())));
            _shadowDistance.SetValueWithoutNotify(preset.ShadowDistance);
            _textureQuality.SetValueWithoutNotify(System.Math.Max(0, _textureQuality.IndexOf(mipLimit.ToString())));
        }

        public override void ResetToDefaults()
        {
            base.ResetToDefaults();
            SyncDetailRowsToPreset(); // defaults follow the (reset) quality level, not the level active at boot
            ApplyAll();
        }

        // The current quality level's authored values (before any of this page's changes).
        private PipelineSnapshot CurrentPreset()
        {
            UniversalRenderPipelineAsset pipeline = ActivePipeline();
            if (pipeline == null)
                return new PipelineSnapshot { RenderScale = 1f, Msaa = 1, ShadowDistance = 50f };

            Snapshot(pipeline);
            return _originals[pipeline];
        }

        private void Snapshot(UniversalRenderPipelineAsset pipeline)
        {
            if (!_originals.ContainsKey(pipeline))
            {
                _originals[pipeline] = new PipelineSnapshot
                {
                    RenderScale = pipeline.renderScale,
                    Msaa = pipeline.msaaSampleCount,
                    ShadowDistance = pipeline.shadowDistance,
                };
            }
        }

        private static UniversalRenderPipelineAsset ActivePipeline()
        {
            RenderPipelineAsset asset = QualitySettings.renderPipeline;
            if (asset == null)
                asset = GraphicsSettings.defaultRenderPipeline;
            return asset as UniversalRenderPipelineAsset;
        }

        public override void Shutdown()
        {
#if UNITY_EDITOR
            foreach (KeyValuePair<UniversalRenderPipelineAsset, PipelineSnapshot> pair in _originals)
            {
                if (pair.Key == null)
                    continue;

                pair.Key.renderScale = pair.Value.RenderScale;
                pair.Key.msaaSampleCount = pair.Value.Msaa;
                pair.Key.shadowDistance = pair.Value.ShadowDistance;
            }

            foreach (KeyValuePair<int, (int VSync, int MipLimit)> pair in _qualityOriginals)
            {
                QualitySettings.SetQualityLevel(pair.Key, applyExpensiveChanges: false);
                QualitySettings.vSyncCount = pair.Value.VSync;
                QualitySettings.globalTextureMipmapLimit = pair.Value.MipLimit;
            }

            QualitySettings.SetQualityLevel(_bootQualityLevel, applyExpensiveChanges: false);
#endif
            _originals.Clear();
            _qualityOriginals.Clear();
        }
    }
}
