using System;
using System.Collections.Generic;
using Fate.Systems.InputActions;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Settings
{
    /// <summary>Which part of an <see cref="InputDefinition"/> a keyboard binding row edits.</summary>
    public enum KeyboardBindingSlot
    {
        Key,
        Positive,
        Negative,
    }

    /// <summary>
    /// One rebindable row: a keyboard slot and (for button actions) a gamepad button slot, side by
    /// side. Left/right picks the slot, confirm (or clicking a slot) waits for the next key or
    /// gamepad button and binds it. Escape or a few seconds of nothing cancels.
    ///
    /// Stores only the player's overrides; an unset slot falls back to the input config's binding,
    /// so changes to the config still reach players who never rebound that slot.
    /// </summary>
    public class InputBindingSetting : SettingItem
    {
        private const float CaptureTimeout = 5f;

        private static readonly KeyCode[] CapturableKeys = BuildCapturableKeys();

        private readonly Func<InputAction, InputDefinition> _defaultLookup;
        private readonly KeyboardBindingSlot _keyboardSlot;

        private KeyCode? _keyboardOverride;
        private GamepadButton? _gamepadOverride;

        private Button _keyboardButton;
        private Button _gamepadButton;

        private int _selectedSlot; // 0 = keyboard, 1 = gamepad
        private int _capturingSlot = -1;
        private int _captureStartFrame;
        private float _captureDeadline;
        private readonly HashSet<(int Pad, GamepadButton Button)> _heldAtCapture = new();

        // Only one row may wait for input at a time (a click on another slot cancels the first).
        private static InputBindingSetting _activeCapture;

        public InputBindingSetting(string key, string label, InputAction action, KeyboardBindingSlot keyboardSlot, Func<InputAction, InputDefinition> defaultLookup)
            : base(key, label)
        {
            Action = action;
            _keyboardSlot = keyboardSlot;
            _defaultLookup = defaultLookup;
        }

        public InputAction Action { get; }

        /// <summary>Button actions can rebind their gamepad button; axis rows show the stick/axis read-only.</summary>
        private bool HasGamepadSlot => _keyboardSlot == KeyboardBindingSlot.Key;

        public bool HasOverride => _keyboardOverride.HasValue || _gamepadOverride.HasValue;

        /// <summary>Writes this row's overrides into <paramref name="definition"/>.</summary>
        public void ApplyTo(InputDefinition definition)
        {
            if (_keyboardOverride.HasValue)
            {
                switch (_keyboardSlot)
                {
                    case KeyboardBindingSlot.Key: definition.KeyboardKey = _keyboardOverride.Value; break;
                    case KeyboardBindingSlot.Positive: definition.KeyboardPositive = _keyboardOverride.Value; break;
                    case KeyboardBindingSlot.Negative: definition.KeyboardNegative = _keyboardOverride.Value; break;
                }
            }

            if (_gamepadOverride.HasValue && HasGamepadSlot)
                definition.GamepadButton = _gamepadOverride.Value;
        }

        // ---- Persistence ----

        public override void Load(string prefix)
        {
            _keyboardOverride = PlayerPrefs.HasKey(prefix + Key + ".kb") ? (KeyCode)PlayerPrefs.GetInt(prefix + Key + ".kb") : null;
            _gamepadOverride = PlayerPrefs.HasKey(prefix + Key + ".pad") ? (GamepadButton)PlayerPrefs.GetInt(prefix + Key + ".pad") : null;
        }

        public override void Save(string prefix)
        {
            SaveSlot(prefix + Key + ".kb", _keyboardOverride.HasValue ? (int)_keyboardOverride.Value : null);
            SaveSlot(prefix + Key + ".pad", _gamepadOverride.HasValue ? (int)_gamepadOverride.Value : null);
        }

        private static void SaveSlot(string key, int? value)
        {
            if (value.HasValue)
                PlayerPrefs.SetInt(key, value.Value);
            else
                PlayerPrefs.DeleteKey(key);
        }

        public override void ResetToDefault()
        {
            CancelCapture();
            if (!HasOverride)
                return;

            _keyboardOverride = null;
            _gamepadOverride = null;
            NotifyChanged();
        }

        // ---- UI ----

        protected override VisualElement CreateControl()
        {
            var container = new VisualElement();
            container.AddToClassList("settings-binding");

            _keyboardButton = CreateButton(string.Empty, () => BeginCapture(0));
            _keyboardButton.AddToClassList("settings-binding__slot");
            container.Add(_keyboardButton);

            _gamepadButton = CreateButton(string.Empty, () => BeginCapture(1));
            _gamepadButton.AddToClassList("settings-binding__slot");
            _gamepadButton.SetEnabled(HasGamepadSlot);
            container.Add(_gamepadButton);

            return container;
        }

        public override void RefreshControl()
        {
            if (_keyboardButton == null)
                return;

            InputDefinition definition = _defaultLookup?.Invoke(Action);

            _keyboardButton.text = _capturingSlot == 0 ? "Press a key..." : KeyName(CurrentKeyboard(definition));
            _gamepadButton.text = _capturingSlot == 1 ? "Press a button..." : GamepadText(definition);

            _keyboardButton.EnableInClassList("settings-binding__slot--selected", _selectedSlot == 0);
            _gamepadButton.EnableInClassList("settings-binding__slot--selected", _selectedSlot == 1);
            _keyboardButton.EnableInClassList("settings-binding__slot--capturing", _capturingSlot == 0);
            _gamepadButton.EnableInClassList("settings-binding__slot--capturing", _capturingSlot == 1);
        }

        private KeyCode CurrentKeyboard(InputDefinition defaults)
        {
            if (_keyboardOverride.HasValue)
                return _keyboardOverride.Value;
            if (defaults == null)
                return KeyCode.None;

            return _keyboardSlot switch
            {
                KeyboardBindingSlot.Positive => defaults.KeyboardPositive,
                KeyboardBindingSlot.Negative => defaults.KeyboardNegative,
                _ => defaults.KeyboardKey,
            };
        }

        private string GamepadText(InputDefinition defaults)
        {
            if (!HasGamepadSlot)
            {
                // Axis rows: the analog control isn't rebindable - show it on the positive row only.
                if (_keyboardSlot != KeyboardBindingSlot.Positive || defaults == null || defaults.GamepadAxis == GamepadAxis.None)
                    return "-";
                return Nicify(defaults.GamepadAxis.ToString());
            }

            GamepadButton button = _gamepadOverride ?? defaults?.GamepadButton ?? GamepadButton.None;
            return button == GamepadButton.None ? "-" : Nicify(button.ToString());
        }

        private static string KeyName(KeyCode key) => key switch
        {
            KeyCode.None => "-",
            KeyCode.Return => "Enter",
            KeyCode.Escape => "Esc",
            KeyCode.UpArrow => "Up",
            KeyCode.DownArrow => "Down",
            KeyCode.LeftArrow => "Left",
            KeyCode.RightArrow => "Right",
            >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)(key - KeyCode.Alpha0)).ToString(),
            _ => Nicify(key.ToString()),
        };

        // "LeftStickX" -> "Left Stick X"
        private static string Nicify(string name)
        {
            var builder = new System.Text.StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                    builder.Append(' ');
                builder.Append(name[i]);
            }
            return builder.ToString();
        }

        // ---- Navigation / capture ----

        public override void Step(int direction)
        {
            if (IsCapturing)
                return;

            _selectedSlot = HasGamepadSlot ? Mathf.Clamp(_selectedSlot + direction, 0, 1) : 0;
            RefreshControl();
        }

        public override void Activate() => BeginCapture(_selectedSlot);

        public override bool IsCapturing => _capturingSlot >= 0;

        private void BeginCapture(int slot)
        {
            if (!IsInteractable || (slot == 1 && !HasGamepadSlot))
                return;

            if (_activeCapture != null && _activeCapture != this)
                _activeCapture.CancelCapture();
            _activeCapture = this;

            _selectedSlot = slot;
            _capturingSlot = slot;
            _captureStartFrame = Time.frameCount;
            _captureDeadline = Time.unscaledTime + CaptureTimeout;

            // Buttons already down (e.g. the one that started this capture) must be released first.
            _heldAtCapture.Clear();
            for (int pad = 1; pad <= GamepadInputMap.MaxGamepads; pad++)
            {
                foreach (GamepadButton button in AllGamepadButtons)
                {
                    if (GamepadInputMap.IsButtonHeld(button, pad))
                        _heldAtCapture.Add((pad, button));
                }
            }

            RefreshControl();
        }

        public override void UpdateCapture()
        {
            if (!IsCapturing)
                return;

            // The key/click that started the capture is still "down" this frame.
            if (Time.frameCount <= _captureStartFrame)
                return;

            if (Input.GetKeyDown(KeyCode.Escape) || Time.unscaledTime > _captureDeadline)
            {
                CancelCapture();
                return;
            }

            if (_capturingSlot == 0)
            {
                foreach (KeyCode key in CapturableKeys)
                {
                    if (Input.GetKeyDown(key))
                    {
                        _keyboardOverride = key;
                        EndCapture();
                        return;
                    }
                }
            }
            else
            {
                for (int pad = 1; pad <= GamepadInputMap.MaxGamepads; pad++)
                {
                    foreach (GamepadButton button in AllGamepadButtons)
                    {
                        bool held = GamepadInputMap.IsButtonHeld(button, pad);
                        if (!held)
                        {
                            _heldAtCapture.Remove((pad, button));
                            continue;
                        }

                        if (_heldAtCapture.Contains((pad, button)))
                            continue;

                        _gamepadOverride = button;
                        EndCapture();
                        return;
                    }
                }
            }
        }

        public override void CancelCapture()
        {
            if (!IsCapturing)
                return;

            _capturingSlot = -1;
            if (_activeCapture == this)
                _activeCapture = null;
            RefreshControl();
        }

        private void EndCapture()
        {
            _capturingSlot = -1;
            if (_activeCapture == this)
                _activeCapture = null;
            NotifyChanged();
        }

        private static readonly GamepadButton[] AllGamepadButtons = BuildGamepadButtons();

        private static GamepadButton[] BuildGamepadButtons()
        {
            var buttons = new List<GamepadButton>();
            foreach (GamepadButton button in Enum.GetValues(typeof(GamepadButton)))
            {
                if (button != GamepadButton.None)
                    buttons.Add(button);
            }
            return buttons.ToArray();
        }

        // Every keyboard key plus the extra mouse buttons. Left/right click are left out - they're
        // how the slot gets clicked in the first place.
        private static KeyCode[] BuildCapturableKeys()
        {
            var keys = new List<KeyCode>();
            foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
            {
                if (key == KeyCode.None || key == KeyCode.Escape || key == KeyCode.Mouse0 || key == KeyCode.Mouse1)
                    continue;
                if (key >= KeyCode.JoystickButton0)
                    continue;
                if (!keys.Contains(key)) // KeyCode has aliased values
                    keys.Add(key);
            }
            return keys.ToArray();
        }
    }
}
