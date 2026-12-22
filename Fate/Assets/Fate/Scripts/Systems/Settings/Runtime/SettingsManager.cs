using System.Collections.Generic;
using Fate.Systems.Utilities;
using UnityEngine;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Owns the settings pages (<see cref="SettingsCategory"/> assets): loads every page in Awake
    /// and applies it in Start, so saved settings take effect at boot whether or not the settings
    /// window is ever opened. Other systems read their page with <see cref="Get{T}"/>.
    ///
    /// Settings are per machine (PlayerPrefs), not per profile.
    ///
    /// Persistent singleton placed in the always-loaded ui boot scene (on the SettingsUI prefab,
    /// next to <see cref="SettingsWindow"/>).
    /// </summary>
    public class SettingsManager : PersistentSingleton<SettingsManager>
    {
        [Tooltip("Pages shown in the settings window, in tab order.")]
        [SerializeField] private List<SettingsCategory> categories = new();

        private bool _initialized;

        public IReadOnlyList<SettingsCategory> Categories => categories;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this)
                return;

            // A null entry is usually a category asset whose script failed to load (it then shows
            // "missing script" in its inspector - reimport it). Say so rather than silently losing a tab.
            int missing = categories.RemoveAll(category => category == null);
            if (missing > 0)
                Debug.LogWarning($"[Settings] {missing} settings categor{(missing == 1 ? "y is" : "ies are")} missing on {name} and won't get a tab. Check the Categories list and reimport any category asset that shows a missing script.", this);
            foreach (SettingsCategory category in categories)
                category.Initialize();

            _initialized = true;
        }

        private void Start()
        {
            if (!_initialized)
                return;

            // Start rather than Awake: some targets (e.g. AudioMixer.SetFloat) ignore values set during Awake.
            foreach (SettingsCategory category in categories)
                category.ApplyAll();
        }

        /// <summary>The page of type <typeparamref name="T"/>, or null if it isn't configured.</summary>
        public T Get<T>() where T : SettingsCategory
        {
            foreach (SettingsCategory category in categories)
            {
                if (category is T match)
                    return match;
            }

            return null;
        }

        /// <summary>Writes every page to PlayerPrefs and flushes to disk.</summary>
        public void SaveAll()
        {
            foreach (SettingsCategory category in categories)
                category.Save();

            PlayerPrefs.Save();
        }

        protected override void OnDestroy()
        {
            if (_initialized)
            {
                foreach (SettingsCategory category in categories)
                    category.Shutdown();
            }

            base.OnDestroy();
        }
    }
}
