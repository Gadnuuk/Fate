using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Base class for one page of settings (Gameplay, Input, Graphics...). A system implements it
    /// by declaring its rows in <see cref="BuildItems"/> and pushing their values into itself in
    /// <see cref="ApplyAll"/>; loading, saving, resetting and the window UI come for free.
    ///
    /// Lifecycle, run by <see cref="SettingsManager"/>:
    /// <see cref="Initialize"/> (build rows, load saved values) in Awake, <see cref="ApplyAll"/> in
    /// Start, then live re-application through <see cref="OnItemChanged"/> as the player edits,
    /// <see cref="Save"/> when the window closes, and <see cref="Shutdown"/> when the manager is
    /// destroyed.
    ///
    /// A ScriptableObject so each page can hold asset references (input actions, an audio mixer)
    /// and so the page list is authored on the manager. Runtime state is rebuilt by
    /// <see cref="Initialize"/>, so nothing leaks between play sessions.
    /// </summary>
    public abstract class SettingsCategory : ScriptableObject
    {
        [Tooltip("Tab label in the settings window.")]
        [SerializeField] private string displayName = "Settings";

        [Tooltip("Prefix for this page's PlayerPrefs keys (Settings.<key>.<item>). Changing it orphans existing saves.")]
        [SerializeField] private string storageKey = "category";

        private readonly List<SettingItem> _items = new();

        public string DisplayName => displayName;

        public IReadOnlyList<SettingItem> Items => _items;

        protected string Prefix => $"Settings.{storageKey}.";

        /// <summary>Builds the rows and loads saved values. Does not apply them - see <see cref="ApplyAll"/>.</summary>
        public void Initialize()
        {
            _items.Clear();
            BuildItems(_items);

            foreach (SettingItem item in _items)
            {
                item.Load(Prefix);
                item.Changed += OnItemChanged;
            }
        }

        public void Save()
        {
            foreach (SettingItem item in _items)
                item.Save(Prefix);
        }

        /// <summary>Returns every row to its default (each change is applied as it happens).</summary>
        public virtual void ResetToDefaults()
        {
            foreach (SettingItem item in _items)
                item.ResetToDefault();
        }

        /// <summary>Declares this page's rows, in display order.</summary>
        protected abstract void BuildItems(List<SettingItem> items);

        /// <summary>Pushes every current value into the system this page controls.</summary>
        public abstract void ApplyAll();

        /// <summary>Called when the player changes <paramref name="item"/>. Applies everything by default; override to apply just what changed.</summary>
        protected virtual void OnItemChanged(SettingItem item) => ApplyAll();

        /// <summary>Called when the manager is destroyed - undo anything that mustn't outlive play (e.g. edits to shared assets).</summary>
        public virtual void Shutdown() { }
    }
}
