using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// One row in a <see cref="SettingsCategory"/>: a value the player can change (or a header /
    /// action) that knows how to persist itself, build its own row, and respond to the settings
    /// window's owner-driven navigation (<see cref="Step"/> for left/right, <see cref="Activate"/>
    /// for confirm). The window itself is generic - a system that needs a new kind of control adds
    /// a new <see cref="SettingItem"/> subclass rather than touching the window.
    ///
    /// Persistence goes through <see cref="PlayerPrefs"/> under the owning category's prefix.
    /// Items with no <see cref="Key"/> (headers, buttons) are never saved.
    /// </summary>
    public abstract class SettingItem
    {
        protected SettingItem(string key, string label)
        {
            Key = key;
            Label = label;
        }

        /// <summary>PlayerPrefs key suffix (the category adds its own prefix). Null for items that store nothing.</summary>
        public string Key { get; }

        public string Label { get; }

        /// <summary>Shown in the window footer while this row is selected.</summary>
        public string Description { get; set; }

        /// <summary>Optional gate - while it returns false the row is greyed out and ignores input. Re-checked whenever any value in the category changes.</summary>
        public Func<bool> InteractableWhen { get; set; }

        public bool IsInteractable => InteractableWhen?.Invoke() ?? true;

        /// <summary>Whether navigation can land on this row (false for headers).</summary>
        public virtual bool IsSelectable => true;

        /// <summary>Raised when the value changes through the player (or a reset) - not on <see cref="Load"/>. The owning category applies the change in response.</summary>
        public event Action<SettingItem> Changed;

        /// <summary>The row built by the last <see cref="BuildRow"/> call, or null if this item isn't on screen.</summary>
        public VisualElement Row { get; private set; }

        protected void NotifyChanged()
        {
            RefreshControl();
            Changed?.Invoke(this);
        }

        // ---- Persistence ----

        /// <summary>Reads the saved value (or keeps the default) without raising <see cref="Changed"/>.</summary>
        public virtual void Load(string prefix) { }

        public virtual void Save(string prefix) { }

        /// <summary>Returns the value to its default, raising <see cref="Changed"/> if it differs.</summary>
        public virtual void ResetToDefault() { }

        // ---- UI ----

        /// <summary>Builds a fresh row (label + control). Called each time the category is shown.</summary>
        public VisualElement BuildRow()
        {
            var row = new VisualElement();
            row.AddToClassList("settings-row");

            if (!IsSelectable)
                row.AddToClassList("settings-row--header");

            var label = new Label(Label);
            label.AddToClassList("settings-row__label");
            row.Add(label);

            VisualElement control = CreateControl();
            if (control != null)
            {
                control.AddToClassList("settings-row__control");
                row.Add(control);
            }

            Row = row;
            RefreshControl();
            RefreshInteractable();
            return row;
        }

        /// <summary>Drops the reference to the on-screen row (the window cleared it).</summary>
        public void ReleaseRow() => Row = null;

        protected abstract VisualElement CreateControl();

        /// <summary>Updates the on-screen control from the current value. Safe to call with no row built.</summary>
        public virtual void RefreshControl() { }

        public void RefreshInteractable()
        {
            if (Row == null)
                return;

            bool interactable = IsInteractable;
            Row.EnableInClassList("settings-row--disabled", !interactable);
            Row.SetEnabled(interactable);
        }

        // ---- Navigation (driven by the settings window's owner) ----

        /// <summary>Left (-1) / right (+1) while this row is selected.</summary>
        public virtual void Step(int direction) { }

        /// <summary>Confirm while this row is selected.</summary>
        public virtual void Activate() { }

        /// <summary>
        /// True while this item is grabbing raw input itself (e.g. waiting for a key to rebind to).
        /// The window stops navigating, ignores menu actions, and calls <see cref="UpdateCapture"/>
        /// every frame until it goes false.
        /// </summary>
        public virtual bool IsCapturing => false;

        public virtual void UpdateCapture() { }

        public virtual void CancelCapture() { }

        // ---- Shared control helpers ----

        protected static Button CreateButton(string text, Action onClick)
        {
            var button = new Button(onClick) { text = text, focusable = false };
            button.AddToClassList("settings-control-button");
            return button;
        }
    }

    /// <summary>A section label between rows. Not selectable, stores nothing.</summary>
    public class HeaderSetting : SettingItem
    {
        public HeaderSetting(string label) : base(null, label) { }

        public override bool IsSelectable => false;

        protected override VisualElement CreateControl() => null;
    }

    /// <summary>A button row that runs <see cref="Action"/> on confirm/click (e.g. "Reset bindings").</summary>
    public class ActionSetting : SettingItem
    {
        private readonly Action _action;
        private readonly string _buttonText;

        public ActionSetting(string label, string buttonText, Action action) : base(null, label)
        {
            _buttonText = buttonText;
            _action = action;
        }

        protected override VisualElement CreateControl() => CreateButton(_buttonText, Activate);

        public override void Activate()
        {
            if (IsInteractable)
                _action?.Invoke();
        }
    }

    /// <summary>A setting holding a single value of <typeparamref name="T"/> with a default.</summary>
    public abstract class ValueSetting<T> : SettingItem
    {
        private T _value;

        protected ValueSetting(string key, string label, T defaultValue) : base(key, label)
        {
            DefaultValue = defaultValue;
            _value = defaultValue;
        }

        public T DefaultValue { get; set; }

        public T Value
        {
            get => _value;
            set
            {
                T sanitized = Sanitize(value);
                if (Equals(_value, sanitized))
                    return;

                _value = sanitized;
                NotifyChanged();
            }
        }

        /// <summary>Sets the value without raising <see cref="SettingItem.Changed"/> - for loading, or a category syncing one item to another.</summary>
        public void SetValueWithoutNotify(T value)
        {
            _value = Sanitize(value);
            RefreshControl();
        }

        public override void ResetToDefault() => Value = DefaultValue;

        protected virtual T Sanitize(T value) => value;
    }

    /// <summary>An on/off setting.</summary>
    public class ToggleSetting : ValueSetting<bool>
    {
        private Button _button;

        public ToggleSetting(string key, string label, bool defaultValue) : base(key, label, defaultValue) { }

        public override void Load(string prefix) =>
            SetValueWithoutNotify(PlayerPrefs.GetInt(prefix + Key, DefaultValue ? 1 : 0) != 0);

        public override void Save(string prefix) => PlayerPrefs.SetInt(prefix + Key, Value ? 1 : 0);

        protected override VisualElement CreateControl()
        {
            _button = CreateButton(string.Empty, Activate);
            _button.AddToClassList("settings-toggle");
            return _button;
        }

        public override void RefreshControl()
        {
            if (_button == null)
                return;

            _button.text = Value ? "On" : "Off";
            _button.EnableInClassList("settings-toggle--on", Value);
        }

        public override void Step(int direction) => Value = direction > 0;

        public override void Activate() => Value = !Value;
    }

    /// <summary>A number in a range, shown as a slider. <see cref="Format"/> turns the value into its label.</summary>
    public class SliderSetting : ValueSetting<float>
    {
        private Slider _slider;
        private Label _valueLabel;

        public SliderSetting(string key, string label, float defaultValue, float min, float max, float step)
            : base(key, label, defaultValue)
        {
            Min = min;
            Max = max;
            StepSize = step;
        }

        public float Min { get; }
        public float Max { get; }
        public float StepSize { get; }

        /// <summary>Formats the value for display. Defaults to two decimals.</summary>
        public Func<float, string> Format { get; set; } = value => value.ToString("0.00");

        protected override float Sanitize(float value)
        {
            value = Mathf.Clamp(value, Min, Max);
            if (StepSize > 0f)
                value = Mathf.Clamp(Min + Mathf.Round((value - Min) / StepSize) * StepSize, Min, Max);
            return value;
        }

        public override void Load(string prefix) => SetValueWithoutNotify(PlayerPrefs.GetFloat(prefix + Key, DefaultValue));

        public override void Save(string prefix) => PlayerPrefs.SetFloat(prefix + Key, Value);

        protected override VisualElement CreateControl()
        {
            var container = new VisualElement();
            container.AddToClassList("settings-slider");

            _slider = new Slider(Min, Max) { focusable = false };
            _slider.AddToClassList("settings-slider__bar");
            _slider.RegisterValueChangedCallback(evt => Value = evt.newValue);

            _valueLabel = new Label();
            _valueLabel.AddToClassList("settings-slider__value");

            container.Add(_slider);
            container.Add(_valueLabel);
            return container;
        }

        public override void RefreshControl()
        {
            _slider?.SetValueWithoutNotify(Value);
            if (_valueLabel != null)
                _valueLabel.text = Format(Value);
        }

        public override void Step(int direction) => Value += direction * (StepSize > 0f ? StepSize : (Max - Min) / 20f);
    }

    /// <summary>
    /// One choice from a list, shown as "◀ option ▶". Saved by option id (not index) so the save
    /// survives the option list changing - e.g. a different monitor offering other resolutions.
    /// </summary>
    public class ChoiceSetting : ValueSetting<int>
    {
        private string[] _ids = Array.Empty<string>();
        private string[] _labels = Array.Empty<string>();
        private Label _valueLabel;

        public ChoiceSetting(string key, string label) : base(key, label, 0) { }

        public int OptionCount => _ids.Length;

        /// <summary>Id of the current option, or null if there are no options.</summary>
        public string SelectedId => Value >= 0 && Value < _ids.Length ? _ids[Value] : null;

        /// <summary>Replaces the option list. Keeps the current selection by id if it's still offered.</summary>
        public void SetOptions(string[] ids, string[] labels, string defaultId)
        {
            string previous = SelectedId;
            _ids = ids ?? Array.Empty<string>();
            _labels = labels ?? _ids;
            DefaultValue = Math.Max(0, IndexOf(defaultId));

            int keep = IndexOf(previous);
            SetValueWithoutNotify(keep >= 0 ? keep : DefaultValue);
        }

        public int IndexOf(string id) => id == null ? -1 : Array.IndexOf(_ids, id);

        /// <summary>Selects the option with <paramref name="id"/>, if present. Raises <see cref="SettingItem.Changed"/>.</summary>
        public void Select(string id)
        {
            int index = IndexOf(id);
            if (index >= 0)
                Value = index;
        }

        protected override int Sanitize(int value) => _ids.Length == 0 ? 0 : Mathf.Clamp(value, 0, _ids.Length - 1);

        public override void Load(string prefix)
        {
            int index = IndexOf(PlayerPrefs.GetString(prefix + Key, null));
            SetValueWithoutNotify(index >= 0 ? index : DefaultValue);
        }

        public override void Save(string prefix)
        {
            if (SelectedId != null)
                PlayerPrefs.SetString(prefix + Key, SelectedId);
        }

        protected override VisualElement CreateControl()
        {
            var container = new VisualElement();
            container.AddToClassList("settings-choice");

            _valueLabel = new Label();
            _valueLabel.AddToClassList("settings-choice__value");

            container.Add(CreateButton("◀", () => Step(-1)));
            container.Add(_valueLabel);
            container.Add(CreateButton("▶", () => Step(1)));
            return container;
        }

        public override void RefreshControl()
        {
            if (_valueLabel != null)
                _valueLabel.text = Value >= 0 && Value < _labels.Length ? _labels[Value] : "-";
        }

        // Wraps, so a single button cycles through everything.
        public override void Step(int direction)
        {
            if (_ids.Length == 0)
                return;

            Value = ((Value + direction) % _ids.Length + _ids.Length) % _ids.Length;
        }

        public override void Activate() => Step(1);
    }
}
