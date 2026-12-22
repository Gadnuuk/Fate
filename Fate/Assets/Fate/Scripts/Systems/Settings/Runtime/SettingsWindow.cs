using System;
using System.Collections.Generic;
using Fate.Systems.Game;
using Fate.Systems.InputActions;
using Fate.Systems.Utilities;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// The settings screen: a full-screen opaque overlay with one tab per
    /// <see cref="SettingsCategory"/> from <see cref="SettingsManager"/>. Each tab's rows are built
    /// by the rows themselves (<see cref="SettingItem.BuildRow"/>), so this window knows nothing
    /// about any specific setting.
    ///
    /// Opened by whoever owns the screen at the time, with the <see cref="PlayerController"/> whose
    /// input should drive it: the player menu passes its owner, the main menu passes the global
    /// controller. Like the player menu, navigation reads that controller's own input (Move X/Y,
    /// Confirm, Back/Menu) rather than UI Toolkit focus, so another gamepad can't steer it.
    /// Up/down moves between rows - the tab strip is the first row, where left/right switches tab -
    /// and left/right changes the selected row's value. Back (or Menu) closes, saving everything.
    /// The mouse works throughout for the keyboard player.
    ///
    /// Lives in the always-loaded ui boot scene, above the player menu.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SettingsWindow : PersistentSingleton<SettingsWindow>
    {
        [Tooltip("Closes the window (or cancels a rebind in progress).")]
        [SerializeField] private InputAction backAction;

        [Tooltip("Also closes the window - lets the same button that opened the pause menu back out.")]
        [SerializeField] private InputAction menuAction;

        [SerializeField] private InputAction confirmAction;

        [Tooltip("Vertical axis that moves between rows (positive = up).")]
        [SerializeField] private InputAction navigateVerticalAction;

        [Tooltip("Horizontal axis that changes values and tabs (positive = right).")]
        [SerializeField] private InputAction navigateHorizontalAction;

        [SerializeField] private float navigateThreshold = 0.5f;

        [Tooltip("Seconds an axis must be held before it starts repeating.")]
        [SerializeField] private float navigateRepeatDelay = 0.35f;

        [Tooltip("Seconds between repeats while the axis stays held.")]
        [SerializeField] private float navigateRepeatInterval = 0.08f;

        /// <summary>True while the window is showing.</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Raised when the window closes, so whatever opened it can restore its own screen.</summary>
        public event Action Closed;

        private VisualElement _root;
        private VisualElement _tabStrip;
        private ScrollView _content;
        private Label _descriptionLabel;
        private Button _resetButton;
        private Button _backButton;

        private readonly List<Button> _tabs = new();
        private readonly List<Entry> _entries = new();
        private int _selectedIndex;
        private int _categoryIndex;

        private PlayerController _driver;
        private int _ignoreActionsUntilFrame = -1;

        private readonly AxisRepeater _vertical = new();
        private readonly AxisRepeater _horizontal = new();

        private SettingsManager _manager;

        /// <summary>One selectable row: the tab strip, a setting, or a footer button.</summary>
        private class Entry
        {
            public VisualElement Element;
            public SettingItem Item;
            public Action<int> Step;
            public Action Activate;
            public string Description;
        }

        private IReadOnlyList<SettingsCategory> Categories => _manager.Categories;

        private SettingsCategory CurrentCategory =>
            _categoryIndex >= 0 && _categoryIndex < Categories.Count ? Categories[_categoryIndex] : null;

        private SettingItem CapturingItem
        {
            get
            {
                SettingsCategory category = CurrentCategory;
                if (category == null)
                    return null;

                foreach (SettingItem item in category.Items)
                {
                    if (item.IsCapturing)
                        return item;
                }

                return null;
            }
        }

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this)
                return;

            _manager = SettingsManager.Instance;

            _root = GetComponent<UIDocument>().rootVisualElement.Q("settings-root");
            _tabStrip = _root.Q("settings-tabs");
            _content = _root.Q<ScrollView>("settings-content");
            _descriptionLabel = _root.Q<Label>("settings-description");
            _resetButton = _root.Q<Button>("settings-reset-button");
            _backButton = _root.Q<Button>("settings-back-button");

            _content.focusable = false;
            _resetButton.focusable = false;
            _backButton.focusable = false;
            _resetButton.clicked += ResetCurrentCategory;
            _backButton.clicked += Close;
            _resetButton.RegisterCallback<PointerEnterEvent>(_ => SelectElement(_resetButton));
            _backButton.RegisterCallback<PointerEnterEvent>(_ => SelectElement(_backButton));

            SetVisible(_root, false);
        }

        // ---- Open / close ----

        /// <summary>
        /// Shows the window, driven by <paramref name="driver"/>'s input. Its current context must
        /// contain the navigation actions above. Ignored if already open.
        /// </summary>
        public void Open(PlayerController driver)
        {
            if (IsOpen || driver == null)
                return;

            _driver = driver;
            _driver.ActionPressed += OnActionPressed;
            IsOpen = true;

            // The press that opened the window mustn't also act inside it.
            _ignoreActionsUntilFrame = Time.frameCount;
            _vertical.Reset();
            _horizontal.Reset();

            BuildTabs();
            ShowCategory(Mathf.Clamp(_categoryIndex, 0, Math.Max(0, Categories.Count - 1)));
            SetVisible(_root, true);
        }

        /// <summary>Saves every page and hides the window.</summary>
        public void Close()
        {
            if (!IsOpen)
                return;

            CapturingItem?.CancelCapture();
            _manager.SaveAll();

            if (_driver != null)
                _driver.ActionPressed -= OnActionPressed;
            _driver = null;

            ClearContent();
            IsOpen = false;
            SetVisible(_root, false);
            Closed?.Invoke();
        }

        private void OnDisable()
        {
            if (IsOpen)
                Close();
        }

        // ---- Tabs and rows ----

        private void BuildTabs()
        {
            _tabStrip.Clear();
            _tabs.Clear();

            for (int i = 0; i < Categories.Count; i++)
            {
                int index = i;
                var tab = new Button(() => ShowCategory(index)) { text = Categories[i].DisplayName, focusable = false };
                tab.AddToClassList("settings-tab");
                tab.RegisterCallback<PointerEnterEvent>(_ => SelectElement(_tabStrip));
                _tabStrip.Add(tab);
                _tabs.Add(tab);
            }
        }

        private void ShowCategory(int index)
        {
            CapturingItem?.CancelCapture();
            ClearContent();

            _categoryIndex = index;
            for (int i = 0; i < _tabs.Count; i++)
                _tabs[i].EnableInClassList("settings-tab--active", i == index);

            _entries.Clear();
            _entries.Add(new Entry
            {
                Element = _tabStrip,
                Step = direction => ShowCategory(WrapCategory(_categoryIndex + direction)),
                Description = "Switch between settings pages.",
            });

            SettingsCategory category = CurrentCategory;
            if (category != null)
            {
                foreach (SettingItem item in category.Items)
                {
                    VisualElement row = item.BuildRow();
                    _content.Add(row);
                    item.Changed += OnItemChanged;

                    if (!item.IsSelectable)
                        continue;

                    var entry = new Entry
                    {
                        Element = row,
                        Item = item,
                        Step = item.Step,
                        Activate = item.Activate,
                        Description = item.Description,
                    };
                    _entries.Add(entry);
                    row.RegisterCallback<PointerEnterEvent>(_ => SelectElement(row));
                }
            }

            _entries.Add(new Entry { Element = _resetButton, Activate = ResetCurrentCategory, Description = "Puts every setting on this page back to its default." });
            _entries.Add(new Entry { Element = _backButton, Activate = Close, Description = "Saves and closes settings." });

            _content.scrollOffset = Vector2.zero;
            Select(0);
        }

        private void ClearContent()
        {
            SettingsCategory category = CurrentCategory;
            if (category != null)
            {
                foreach (SettingItem item in category.Items)
                {
                    item.Changed -= OnItemChanged;
                    item.ReleaseRow();
                }
            }

            _content.Clear();
            _entries.Clear();
        }

        private int WrapCategory(int index)
        {
            int count = Categories.Count;
            return count == 0 ? 0 : (index % count + count) % count;
        }

        // A change can enable/disable other rows (e.g. V-Sync gates the frame rate limit).
        private void OnItemChanged(SettingItem changed)
        {
            SettingsCategory category = CurrentCategory;
            if (category == null)
                return;

            foreach (SettingItem item in category.Items)
            {
                item.RefreshControl();
                item.RefreshInteractable();
            }
        }

        private void ResetCurrentCategory() => CurrentCategory?.ResetToDefaults();

        // ---- Selection ----

        private void SelectElement(VisualElement element)
        {
            if (CapturingItem != null)
                return;

            int index = _entries.FindIndex(entry => entry.Element == element);
            if (index >= 0)
                Select(index);
        }

        private void Select(int index)
        {
            if (index < 0 || index >= _entries.Count)
                return;

            _selectedIndex = index;
            for (int i = 0; i < _entries.Count; i++)
                _entries[i].Element.EnableInClassList("settings-selected", i == index);

            Entry selected = _entries[index];
            _descriptionLabel.text = selected.Description ?? string.Empty;

            if (selected.Item != null)
                _content.ScrollTo(selected.Element);
        }

        private void MoveSelection(int direction)
        {
            int count = _entries.Count;
            if (count == 0)
                return;

            // Skip rows that are currently disabled.
            int index = _selectedIndex;
            for (int i = 0; i < count; i++)
            {
                index = ((index + direction) % count + count) % count;
                SettingItem item = _entries[index].Item;
                if (item == null || item.IsInteractable)
                    break;
            }

            Select(index);
        }

        // ---- Input ----

        private void OnActionPressed(InputAction action)
        {
            if (!IsOpen || Time.frameCount <= _ignoreActionsUntilFrame || CapturingItem != null)
                return;

            if (action == backAction || action == menuAction)
            {
                Close();
            }
            else if (action == confirmAction && _selectedIndex < _entries.Count)
            {
                Entry entry = _entries[_selectedIndex];
                if (entry.Item == null || entry.Item.IsInteractable)
                    entry.Activate?.Invoke();
            }
        }

        private void Update()
        {
            if (!IsOpen)
                return;

            if (_driver == null)
            {
                Close();
                return;
            }

            SettingItem capturing = CapturingItem;
            if (capturing != null)
            {
                capturing.UpdateCapture();
                if (!capturing.IsCapturing)
                    _ignoreActionsUntilFrame = Time.frameCount; // the bound key mustn't also navigate
                return;
            }

            float now = Time.unscaledTime; // keeps working while paused
            int vertical = _vertical.Update(_driver.GetAxis(navigateVerticalAction), navigateThreshold, navigateRepeatDelay, navigateRepeatInterval, now);
            if (vertical != 0)
                MoveSelection(-vertical); // up = previous row

            int horizontal = _horizontal.Update(_driver.GetAxis(navigateHorizontalAction), navigateThreshold, navigateRepeatDelay, navigateRepeatInterval, now);
            if (horizontal != 0 && _selectedIndex < _entries.Count)
            {
                Entry entry = _entries[_selectedIndex];
                if (entry.Item == null || entry.Item.IsInteractable)
                    entry.Step?.Invoke(horizontal);
            }
        }

        /// <summary>Turns a held axis into discrete steps: one on press, then repeats after a delay.</summary>
        private class AxisRepeater
        {
            private int _heldDirection;
            private float _nextTime;

            public void Reset() => _heldDirection = 0;

            public int Update(float value, float threshold, float delay, float interval, float now)
            {
                int direction = value > threshold ? 1 : value < -threshold ? -1 : 0;
                if (direction == 0)
                {
                    _heldDirection = 0;
                    return 0;
                }

                if (direction != _heldDirection)
                {
                    _heldDirection = direction;
                    _nextTime = now + delay;
                    return direction;
                }

                if (now < _nextTime)
                    return 0;

                _nextTime = now + interval;
                return direction;
            }
        }

        private static void SetVisible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        // Static state survives entering play mode when domain reload is disabled - start clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => IsOpen = false;
    }
}
