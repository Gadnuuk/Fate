using System.Collections.Generic;
using Fate.Systems.InputActions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Input settings: look sensitivity (mouse and gamepad separately), invert look, and key /
    /// button rebinding for the actions listed in <see cref="rebindableActions"/>.
    ///
    /// Everything is pushed into the scene's <see cref="InputManager"/> as runtime overrides
    /// (<see cref="InputManager.SetBindingOverride"/>, <see cref="InputManager.SetAxisScale"/>) -
    /// the input config asset itself is never changed. If no InputManager is loaded yet when
    /// settings apply, they're applied as soon as a scene brings one in.
    /// </summary>
    [CreateAssetMenu(fileName = "InputSettings", menuName = "Fate/Settings/Input Settings")]
    public class InputSettingsCategory : SettingsCategory
    {
        [Tooltip("The config the InputManager runs - source of the default bindings shown and reset to.")]
        [SerializeField] private InputConfig inputConfig;

        [Tooltip("Horizontal look axes - scaled by the sensitivity settings.")]
        [SerializeField] private List<InputAction> horizontalLookAxes = new();

        [Tooltip("Vertical look axes - scaled by the sensitivity settings and flipped by Invert Look.")]
        [SerializeField] private List<InputAction> verticalLookAxes = new();

        [Tooltip("Actions the player can rebind, in display order. Axis actions get a row per direction.")]
        [SerializeField] private List<InputAction> rebindableActions = new();

        private SliderSetting _mouseSensitivity;
        private SliderSetting _gamepadSensitivity;
        private ToggleSetting _invertLook;
        private readonly List<InputBindingSetting> _bindings = new();

        private InputManager _inputManager;
        private bool _waitingForInputManager;

        protected override void BuildItems(List<SettingItem> items)
        {
            _bindings.Clear();
            _inputManager = null;

            _mouseSensitivity = new SliderSetting("mouseSensitivity", "Mouse Sensitivity", 1f, 0.1f, 5f, 0.05f)
            {
                Description = "How fast the mouse turns the camera.",
                Format = value => $"{value:0.00}x",
            };
            _gamepadSensitivity = new SliderSetting("gamepadSensitivity", "Gamepad Sensitivity", 1f, 0.1f, 5f, 0.05f)
            {
                Description = "How fast the right stick turns the camera.",
                Format = value => $"{value:0.00}x",
            };
            _invertLook = new ToggleSetting("invertLook", "Invert Look Up/Down", false)
            {
                Description = "Pushing up looks down, and the other way round.",
            };

            items.Add(new HeaderSetting("Sensitivity"));
            items.Add(_mouseSensitivity);
            items.Add(_gamepadSensitivity);
            items.Add(_invertLook);

            items.Add(new HeaderSetting("Controls  (keyboard / gamepad)"));
            foreach (InputAction action in rebindableActions)
            {
                if (action == null)
                    continue;

                string name = string.IsNullOrEmpty(action.ActionName) ? action.name : action.ActionName;
                InputDefinition definition = GetDefaultDefinition(action);

                if (definition != null && definition.Kind == InputKind.Axis)
                {
                    AddBinding(items, $"bind.{action.name}.pos", $"{name} +", action, KeyboardBindingSlot.Positive);
                    AddBinding(items, $"bind.{action.name}.neg", $"{name} -", action, KeyboardBindingSlot.Negative);
                }
                else
                {
                    AddBinding(items, $"bind.{action.name}", name, action, KeyboardBindingSlot.Key);
                }
            }

            items.Add(new ActionSetting("Reset Controls", "Reset", ResetBindings)
            {
                Description = "Puts every key and button back to its default. Sensitivity is unchanged.",
            });
        }

        private void AddBinding(List<SettingItem> items, string key, string label, InputAction action, KeyboardBindingSlot slot)
        {
            var binding = new InputBindingSetting(key, label, action, slot, GetDefaultDefinition)
            {
                Description = "Confirm or click a slot, then press the new key or button. Esc cancels.",
            };
            _bindings.Add(binding);
            items.Add(binding);
        }

        private void ResetBindings()
        {
            foreach (InputBindingSetting binding in _bindings)
                binding.ResetToDefault();
        }

        public override void ApplyAll()
        {
            InputManager manager = FindInputManager();
            if (manager == null)
            {
                WaitForInputManager();
                return;
            }

            float mouse = _mouseSensitivity.Value;
            float gamepad = _gamepadSensitivity.Value;
            float invert = _invertLook.Value ? -1f : 1f;

            foreach (InputAction axis in horizontalLookAxes)
                manager.SetAxisScale(axis, mouse, gamepad);
            foreach (InputAction axis in verticalLookAxes)
                manager.SetAxisScale(axis, mouse * invert, gamepad * invert);

            ApplyBindings(manager);
        }

        protected override void OnItemChanged(SettingItem item)
        {
            if (item is InputBindingSetting)
            {
                InputManager manager = FindInputManager();
                if (manager != null)
                    ApplyBindings(manager);
                return;
            }

            ApplyAll();
        }

        private void ApplyBindings(InputManager manager)
        {
            manager.ClearAllBindingOverrides();

            // An action can have several rows (axis +/-), so group them into one override per action.
            var rowsByAction = new Dictionary<InputAction, List<InputBindingSetting>>();
            foreach (InputBindingSetting binding in _bindings)
            {
                if (!binding.HasOverride)
                    continue;

                if (!rowsByAction.TryGetValue(binding.Action, out List<InputBindingSetting> rows))
                    rowsByAction[binding.Action] = rows = new List<InputBindingSetting>();
                rows.Add(binding);
            }

            foreach (KeyValuePair<InputAction, List<InputBindingSetting>> pair in rowsByAction)
            {
                manager.SetBindingOverride(pair.Key, definition =>
                {
                    foreach (InputBindingSetting row in pair.Value)
                        row.ApplyTo(definition);
                });
            }
        }

        private InputDefinition GetDefaultDefinition(InputAction action)
        {
            if (inputConfig == null || action == null)
                return null;

            foreach (InputBinding binding in inputConfig.Bindings)
            {
                if (binding.Action == action)
                    return binding.Definition;
            }

            return null;
        }

        private InputManager FindInputManager()
        {
            if (_inputManager == null)
                _inputManager = FindFirstObjectByType<InputManager>();
            return _inputManager;
        }

        private void WaitForInputManager()
        {
            if (_waitingForInputManager)
                return;

            _waitingForInputManager = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (FindInputManager() == null)
                return;

            StopWaiting();
            ApplyAll();
        }

        private void StopWaiting()
        {
            if (!_waitingForInputManager)
                return;

            _waitingForInputManager = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        public override void Shutdown() => StopWaiting();
    }
}
