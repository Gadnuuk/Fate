using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.InputActions
{
    /// <summary>
    /// Listens to legacy Unity input (<see cref="Input"/>) for every binding declared in its
    /// <see cref="InputConfig"/>, and every frame updates each bound <see cref="InputAction"/>'s
    /// current button/axis state *per <see cref="InputDevice"/>* (keyboard, and gamepad slots
    /// 1-4 independently), firing <see cref="ActionPressed"/>/<see cref="ActionReleased"/> with
    /// the device that triggered the transition. Knows nothing about contexts, possession, or
    /// which device a player cares about - <c>PlayerController</c> filters that.
    ///
    /// Runs before ordinary scripts so every consumer sees this frame's state, and press/release
    /// events fire before the Updates that check for them.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class InputManager : MonoBehaviour
    {
        private static readonly InputDevice[] AllDevices =
        {
            InputDevice.Keyboard, InputDevice.Gamepad1, InputDevice.Gamepad2, InputDevice.Gamepad3, InputDevice.Gamepad4,
        };

        [SerializeField]
        private InputConfig config;

        public event Action<InputAction, InputDevice> ActionPressed;
        public event Action<InputAction, InputDevice> ActionReleased;

        private readonly Dictionary<(InputAction, InputDevice), bool> _buttonStates = new();
        private readonly Dictionary<(InputAction, InputDevice), float> _axisValues = new();

        // Player rebinds (see SetBindingOverride). Kept apart from the config asset so rebinding at
        // runtime never writes into the ScriptableObject (which would persist in the editor).
        private readonly Dictionary<InputAction, InputDefinition> _overrides = new();

        // Per-action multipliers applied to axis values after the -1..1 clamp (see SetAxisScale).
        private readonly Dictionary<InputAction, (float Keyboard, float Gamepad)> _axisScales = new();

        /// <summary>Raised after a binding override is set or cleared.</summary>
        public event Action BindingsChanged;

        public InputConfig Config
        {
            get => config;
            set => config = value;
        }

        private void Update()
        {
            if (config == null)
                return;

            foreach (InputBinding binding in config.Bindings)
            {
                if (binding.Action == null)
                    continue;

                InputDefinition definition = GetDefinition(binding.Action) ?? binding.Definition;
                if (definition.Kind == InputKind.Button)
                    UpdateButtonAllDevices(binding.Action, definition);
                else
                    UpdateAxisAllDevices(binding.Action, definition);
            }
        }

        // ---- Runtime binding overrides and axis scaling (driven by the Input settings) ----

        /// <summary>The binding currently in effect for <paramref name="action"/>: the player's override if one is set, otherwise the config's. Null if the config doesn't bind it. Treat as read-only - change it through <see cref="SetBindingOverride"/>.</summary>
        public InputDefinition GetDefinition(InputAction action)
        {
            if (action == null)
                return null;

            return _overrides.TryGetValue(action, out InputDefinition definition) ? definition : GetDefaultDefinition(action);
        }

        /// <summary>The binding the config asset declares for <paramref name="action"/>, ignoring any override.</summary>
        public InputDefinition GetDefaultDefinition(InputAction action)
        {
            if (config == null || action == null)
                return null;

            foreach (InputBinding binding in config.Bindings)
            {
                if (binding.Action == action)
                    return binding.Definition;
            }

            return null;
        }

        /// <summary>
        /// Replaces <paramref name="action"/>'s binding with a copy of the one currently in effect,
        /// changed by <paramref name="edit"/>. The config asset is never modified.
        /// </summary>
        public void SetBindingOverride(InputAction action, Action<InputDefinition> edit)
        {
            InputDefinition current = GetDefinition(action);
            if (current == null || edit == null)
                return;

            InputDefinition copy = JsonUtility.FromJson<InputDefinition>(JsonUtility.ToJson(current));
            edit(copy);
            _overrides[action] = copy;
            BindingsChanged?.Invoke();
        }

        /// <summary>Drops <paramref name="action"/>'s override, returning it to the config's binding.</summary>
        public void ClearBindingOverride(InputAction action)
        {
            if (action != null && _overrides.Remove(action))
                BindingsChanged?.Invoke();
        }

        /// <summary>Drops every override.</summary>
        public void ClearAllBindingOverrides()
        {
            if (_overrides.Count == 0)
                return;

            _overrides.Clear();
            BindingsChanged?.Invoke();
        }

        /// <summary>
        /// Multiplies <paramref name="action"/>'s axis value by <paramref name="keyboardScale"/> on
        /// the keyboard/mouse device and <paramref name="gamepadScale"/> on gamepads - sensitivity
        /// and inversion (negative scale). Applied after the -1..1 clamp, so a scaled axis can read
        /// beyond that range.
        /// </summary>
        public void SetAxisScale(InputAction action, float keyboardScale, float gamepadScale)
        {
            if (action == null)
                return;

            if (Mathf.Approximately(keyboardScale, 1f) && Mathf.Approximately(gamepadScale, 1f))
                _axisScales.Remove(action);
            else
                _axisScales[action] = (keyboardScale, gamepadScale);
        }

        /// <summary>Whether this action is held. If <paramref name="device"/> is null, returns true if it's held on any device.</summary>
        public bool GetButton(InputAction action, InputDevice? device = null)
        {
            if (device.HasValue)
                return _buttonStates.GetValueOrDefault((action, device.Value), false);

            foreach (InputDevice candidate in AllDevices)
            {
                if (_buttonStates.GetValueOrDefault((action, candidate), false))
                    return true;
            }

            return false;
        }

        /// <summary>The current value (-1..1, or beyond if scaled - see <see cref="SetAxisScale"/> - or driven by the mouse, which isn't clamped) of an axis action. If <paramref name="device"/> is null, returns the value from whichever device is driven furthest from zero.</summary>
        public float GetAxis(InputAction action, InputDevice? device = null)
        {
            if (device.HasValue)
                return _axisValues.GetValueOrDefault((action, device.Value), 0f);

            float best = 0f;
            foreach (InputDevice candidate in AllDevices)
            {
                float value = _axisValues.GetValueOrDefault((action, candidate), 0f);
                if (Mathf.Abs(value) > Mathf.Abs(best))
                    best = value;
            }

            return best;
        }

        private void UpdateButtonAllDevices(InputAction action, InputDefinition definition)
        {
            UpdateButton(action, InputDevice.Keyboard, ReadKeyboardButton(definition));

            for (int gamepadIndex = 1; gamepadIndex <= GamepadInputMap.MaxGamepads; gamepadIndex++)
                UpdateButton(action, IndexToGamepadDevice(gamepadIndex), ReadGamepadButton(definition, gamepadIndex));
        }

        private void UpdateAxisAllDevices(InputAction action, InputDefinition definition)
        {
            (float keyboardScale, float gamepadScale) = _axisScales.TryGetValue(action, out var scale) ? scale : (1f, 1f);

            _axisValues[(action, InputDevice.Keyboard)] = ReadKeyboardAxis(definition) * keyboardScale;

            for (int gamepadIndex = 1; gamepadIndex <= GamepadInputMap.MaxGamepads; gamepadIndex++)
                _axisValues[(action, IndexToGamepadDevice(gamepadIndex))] = ReadGamepadAxis(definition, gamepadIndex) * gamepadScale;
        }

        private void UpdateButton(InputAction action, InputDevice device, bool held)
        {
            var key = (action, device);
            bool wasHeld = _buttonStates.GetValueOrDefault(key, false);
            _buttonStates[key] = held;

            if (held && !wasHeld)
                ActionPressed?.Invoke(action, device);
            else if (!held && wasHeld)
                ActionReleased?.Invoke(action, device);
        }

        private static bool ReadKeyboardButton(InputDefinition definition) =>
            definition.KeyboardKey != KeyCode.None && Input.GetKey(definition.KeyboardKey);

        private static bool ReadGamepadButton(InputDefinition definition, int gamepadIndex) =>
            GamepadInputMap.IsButtonHeld(definition.GamepadButton, gamepadIndex);

        /// <summary>
        /// Frame rate the mouse contribution is normalised against - see <see cref="ReadKeyboardAxis"/>.
        /// </summary>
        private const float MouseReferenceFrameRate = 60f;

        /// <summary>
        /// Keys give -1..1. The mouse adds its delta converted to a *rate*: consumers treat axis
        /// values as "fraction of full speed" and multiply by speed * deltaTime, so the delta is
        /// divided by this frame's duration (normalised so one 60 fps frame reads the same as
        /// before). That keeps mouse look the same at any frame rate. The mouse part is not
        /// clamped - a fast flick reads well past 1, like a real mouse should - only the keys are.
        /// </summary>
        private static float ReadKeyboardAxis(InputDefinition definition)
        {
            float keys = 0f;
            if (definition.KeyboardPositive != KeyCode.None && Input.GetKey(definition.KeyboardPositive))
                keys += 1f;
            if (definition.KeyboardNegative != KeyCode.None && Input.GetKey(definition.KeyboardNegative))
                keys -= 1f;

            float mouse = 0f;
            if (definition.MouseAxis == MouseAxis.ScrollWheel)
            {
                // Discrete notches, not motion - a rate would make one notch read differently at different frame rates.
                mouse = Input.mouseScrollDelta.y * definition.MouseSensitivity;
            }
            else if (definition.MouseAxis != MouseAxis.None)
            {
                float frameSeconds = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
                mouse = ReadMouseAxis(definition.MouseAxis) * definition.MouseSensitivity / (frameSeconds * MouseReferenceFrameRate);
            }

            return Mathf.Clamp(keys, -1f, 1f) + mouse;
        }

        private static float ReadMouseAxis(MouseAxis axis) => axis switch
        {
            MouseAxis.X => Input.GetAxis("Mouse X"),
            MouseAxis.Y => Input.GetAxis("Mouse Y"),
            _ => 0f,
        };

        private static float ReadGamepadAxis(InputDefinition definition, int gamepadIndex)
        {
            float value = 0f;

            string axisName = GamepadInputMap.GetAxisName(definition.GamepadAxis, gamepadIndex, out bool invert);
            if (!string.IsNullOrEmpty(axisName))
            {
                float raw = Input.GetAxis(axisName);
                value += invert ? -raw : raw;
            }

            if (GamepadInputMap.IsButtonHeld(definition.GamepadPositive, gamepadIndex))
                value += 1f;
            if (GamepadInputMap.IsButtonHeld(definition.GamepadNegative, gamepadIndex))
                value -= 1f;

            return Mathf.Clamp(value, -1f, 1f);
        }

        private static InputDevice IndexToGamepadDevice(int gamepadIndex) => gamepadIndex switch
        {
            1 => InputDevice.Gamepad1,
            2 => InputDevice.Gamepad2,
            3 => InputDevice.Gamepad3,
            4 => InputDevice.Gamepad4,
            _ => throw new ArgumentOutOfRangeException(nameof(gamepadIndex), gamepadIndex, "Only gamepad slots 1-4 are supported."),
        };
    }
}
