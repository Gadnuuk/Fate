using System;
using System.Collections.Generic;
using Fate.Systems.Game;
using Fate.Systems.InputActions;
using Fate.Systems.Lobby;
using Fate.Systems.Settings;
using Fate.Systems.Utilities;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.PlayerMenu
{
    /// <summary>
    /// The in-game player menu (Escape / gamepad Start). One full-screen overlay for the whole
    /// screen, split-screen included, driven only by the player who opened it (the "owner").
    ///
    /// Opening it:
    /// - switches the owner's <see cref="PlayerController"/> onto <see cref="menuContext"/>, so
    ///   their gameplay input stops and only menu actions get through;
    /// - if every player in the session is on this machine (<see cref="SessionManager.AllPlayersLocal"/>),
    ///   pauses gameplay via <see cref="GamePause"/> and blocks every other local player's input
    ///   too. With remote players present nothing pauses - only the owner stops playing.
    ///
    /// The cursor follows automatically: the menu context is Free, so <see cref="CursorController"/>
    /// frees it when the owner is the keyboard player (and when other local players are blocked).
    ///
    /// Navigation reads the owner's own input (Move Y, Confirm, Back, Menu) rather than UI
    /// Toolkit's built-in navigation, which takes input from every gamepad at once. Buttons are
    /// non-focusable for the same reason; the mouse still works for the keyboard player.
    ///
    /// Lives in the always-loaded ui boot scene.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class PlayerMenuController : PersistentSingleton<PlayerMenuController>
    {
        [Tooltip("Context the owner's controller is switched to while the menu is open. Must contain the menu, back, confirm and navigate actions below.")]
        [SerializeField] private InputContext menuContext;

        [Tooltip("Opens the menu from gameplay (must also be in each pawn's gameplay context) and closes it again.")]
        [SerializeField] private InputAction menuAction;

        [Tooltip("Closes the confirm prompt, or the menu when no prompt is showing.")]
        [SerializeField] private InputAction backAction;

        [SerializeField] private InputAction confirmAction;

        [Tooltip("Vertical axis used to move the selection (positive = up).")]
        [SerializeField] private InputAction navigateAction;

        [SerializeField] private float navigateThreshold = 0.5f;

        [Tooltip("Seconds an axis must be held before the selection starts repeating.")]
        [SerializeField] private float navigateRepeatDelay = 0.35f;

        [Tooltip("Seconds between repeats while the axis stays held.")]
        [SerializeField] private float navigateRepeatInterval = 0.12f;

        /// <summary>True while the menu is showing.</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Raised when the menu opens (true) or closes (false). Static so listeners (e.g. the HUD) never force this singleton into existence.</summary>
        public static event Action<bool> OpenChanged;

        private VisualElement _root;
        private VisualElement _mainPanel;
        private VisualElement _confirmPanel;
        private Label _titleLabel;
        private Label _ownerLabel;
        private Label _confirmMessageLabel;
        private Button _resumeButton;
        private Button _settingsButton;
        private Button _restartButton;
        private Button _lobbyButton;
        private Button _mainMenuButton;
        private Button _confirmYesButton;
        private Button _confirmNoButton;

        private readonly List<Button> _selectableButtons = new();
        private int _selectedIndex;

        private PlayerController _owner;
        private bool _pausedByMenu;
        private readonly HashSet<PlayerController> _overriddenControllers = new();
        private Action _pendingConfirmAction;

        private int _heldNavigateDirection;
        private float _nextNavigateTime;

        // Set while this menu has the settings window open on top of it.
        private bool _settingsOpen;
        private int _settingsClosedFrame = -1;

        private static SessionManager Session => SessionManager.Instance;

        private void OnEnable()
        {
            if (Instance != this)
                return;

            CacheElements();
            RegisterButton(_resumeButton, Close);
            RegisterButton(_settingsButton, OnSettings);
            RegisterButton(_restartButton, OnRestart);
            RegisterButton(_lobbyButton, OnReturnToLobby);
            RegisterButton(_mainMenuButton, OnReturnToMainMenu);
            RegisterButton(_confirmYesButton, OnConfirmYes);
            RegisterButton(_confirmNoButton, ShowMainPanel);
            SetVisible(_root, false);

            PlayerControllerManager.Instance.ControllerActionPressed += OnControllerActionPressed;
            SettingsWindow.Instance.Closed += OnSettingsClosed;
        }

        private void OnDisable()
        {
            if (IsOpen)
                Close();

            SettingsWindow settings = FindFirstObjectByType<SettingsWindow>();
            if (settings != null)
                settings.Closed -= OnSettingsClosed;

            PlayerControllerManager manager = FindFirstObjectByType<PlayerControllerManager>();
            if (manager != null)
                manager.ControllerActionPressed -= OnControllerActionPressed;
        }

        private void CacheElements()
        {
            _root = GetComponent<UIDocument>().rootVisualElement.Q("player-menu-root");
            _mainPanel = _root.Q("player-menu-panel");
            _confirmPanel = _root.Q("player-menu-confirm");
            _titleLabel = _root.Q<Label>("player-menu-title");
            _ownerLabel = _root.Q<Label>("player-menu-owner");
            _confirmMessageLabel = _root.Q<Label>("confirm-message");
            _resumeButton = _root.Q<Button>("resume-button");
            _settingsButton = _root.Q<Button>("settings-button");
            _restartButton = _root.Q<Button>("restart-button");
            _lobbyButton = _root.Q<Button>("lobby-button");
            _mainMenuButton = _root.Q<Button>("main-menu-button");
            _confirmYesButton = _root.Q<Button>("confirm-yes-button");
            _confirmNoButton = _root.Q<Button>("confirm-no-button");
        }

        private void RegisterButton(Button button, Action onActivate)
        {
            button.focusable = false;
            button.clicked += onActivate;
            button.RegisterCallback<PointerEnterEvent>(_ => Select(_selectableButtons.IndexOf(button)));
        }

        // ---- Open / close ----

        /// <summary>Opens the menu for <paramref name="owner"/>. Ignored if it's already open.</summary>
        public void Open(PlayerController owner)
        {
            if (IsOpen || owner == null)
                return;

            _owner = owner;
            IsOpen = true;

            _owner.SetContextOverride(menuContext);
            _overriddenControllers.Add(_owner);

            if (SessionManager.AllPlayersLocal)
            {
                GamePause.Pause();
                _pausedByMenu = true;
                BlockOtherLocalPlayers();
            }

            _ownerLabel.text = _owner.OwnerPlayerId.HasValue ? _owner.OwnerPlayerId.Value.Tag : string.Empty;
            RefreshTitle();
            ShowMainPanel();
            SetVisible(_root, true);
            OpenChanged?.Invoke(true);
        }

        /// <summary>Closes the menu, restoring every player's input and resuming gameplay if the menu paused it.</summary>
        public void Close()
        {
            if (!IsOpen)
                return;

            if (_settingsOpen)
                SettingsWindow.Instance.Close(); // OnSettingsClosed clears the flag

            foreach (PlayerController controller in _overriddenControllers)
            {
                if (controller != null)
                    controller.ClearContextOverride();
            }
            _overriddenControllers.Clear();

            if (_pausedByMenu)
            {
                GamePause.Resume();
                _pausedByMenu = false;
            }

            _owner = null;
            _pendingConfirmAction = null;
            IsOpen = false;
            SetVisible(_root, false);
            OpenChanged?.Invoke(false);
        }

        private void BlockOtherLocalPlayers()
        {
            foreach (PlayerController controller in PlayerControllerManager.Instance.ActiveControllers)
            {
                if (controller == null || controller == _owner)
                    continue;

                controller.SetContextOverride(null);
                _overriddenControllers.Add(controller);
            }
        }

        private void UnblockOtherLocalPlayers()
        {
            _overriddenControllers.RemoveWhere(controller =>
            {
                if (controller == null)
                    return true;
                if (controller == _owner)
                    return false;

                controller.ClearContextOverride();
                return true;
            });
        }

        private void RefreshTitle() => _titleLabel.text = _pausedByMenu ? "Paused" : "Menu";

        // ---- Input ----

        private void OnControllerActionPressed(PlayerController controller, InputAction action)
        {
            if (!IsOpen)
            {
                // Only a player actually in the game (driving a pawn) can open it.
                if (action == menuAction && controller.PossessedPawn != null)
                    Open(controller);
                return;
            }

            if (controller != _owner)
                return;

            // The settings window reads the owner's input itself while it's up. Also skip the frame
            // it closed in, so the Back/Menu press that closed it doesn't close this menu too.
            if (_settingsOpen || Time.frameCount == _settingsClosedFrame)
                return;

            if (action == menuAction)
                Close();
            else if (action == backAction)
                Back();
            else if (action == confirmAction)
                ActivateSelected();
        }

        private void Update()
        {
            if (!IsOpen)
                return;

            // The owner left (controller despawned) or lost their pawn (e.g. the host restarted or
            // returned everyone to the lobby) - nothing left to resume into.
            if (_owner == null || _owner.PossessedPawn == null)
            {
                Close();
                return;
            }

            // A remote player joined while paused - their game can't be paused from here, so stop
            // pausing for everyone else too. The owner keeps the menu.
            if (_pausedByMenu && !SessionManager.AllPlayersLocal)
            {
                GamePause.Resume();
                _pausedByMenu = false;
                UnblockOtherLocalPlayers();
                RefreshTitle();
            }

            if (!_settingsOpen)
                UpdateNavigation();
        }

        private void UpdateNavigation()
        {
            float value = _owner.GetAxis(navigateAction);
            int direction = value > navigateThreshold ? -1 : value < -navigateThreshold ? 1 : 0; // up = previous item

            if (direction == 0)
            {
                _heldNavigateDirection = 0;
                return;
            }

            float now = Time.unscaledTime; // keeps working while timeScale is 0
            if (direction != _heldNavigateDirection)
            {
                _heldNavigateDirection = direction;
                _nextNavigateTime = now + navigateRepeatDelay;
                MoveSelection(direction);
            }
            else if (now >= _nextNavigateTime)
            {
                _nextNavigateTime = now + navigateRepeatInterval;
                MoveSelection(direction);
            }
        }

        private void Back()
        {
            if (_pendingConfirmAction != null)
                ShowMainPanel();
            else
                Close();
        }

        // ---- Panels and selection ----

        private void ShowMainPanel()
        {
            _pendingConfirmAction = null;
            SetVisible(_confirmPanel, false);
            SetVisible(_mainPanel, true);

            SetVisible(_restartButton, CanRestart());

            _selectableButtons.Clear();
            foreach (Button button in new[] { _resumeButton, _settingsButton, _restartButton, _lobbyButton, _mainMenuButton })
            {
                if (button.style.display != DisplayStyle.None)
                    _selectableButtons.Add(button);
            }

            Select(0);
        }

        private void ShowConfirm(string message, Action onConfirm)
        {
            _pendingConfirmAction = onConfirm;
            _confirmMessageLabel.text = message;
            SetVisible(_mainPanel, false);
            SetVisible(_confirmPanel, true);

            _selectableButtons.Clear();
            _selectableButtons.Add(_confirmNoButton); // safe default: a stray Confirm press backs out
            _selectableButtons.Add(_confirmYesButton);
            Select(0);
        }

        private void MoveSelection(int direction)
        {
            if (_selectableButtons.Count == 0)
                return;

            int count = _selectableButtons.Count;
            Select(((_selectedIndex + direction) % count + count) % count);
        }

        private void Select(int index)
        {
            if (index < 0 || index >= _selectableButtons.Count)
                return;

            _selectedIndex = index;
            for (int i = 0; i < _selectableButtons.Count; i++)
                _selectableButtons[i].EnableInClassList("player-menu-button--selected", i == index);
        }

        private void ActivateSelected()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _selectableButtons.Count)
                return;

            Button button = _selectableButtons[_selectedIndex];
            if (button == _resumeButton) Close();
            else if (button == _settingsButton) OnSettings();
            else if (button == _restartButton) OnRestart();
            else if (button == _lobbyButton) OnReturnToLobby();
            else if (button == _mainMenuButton) OnReturnToMainMenu();
            else if (button == _confirmYesButton) OnConfirmYes();
            else if (button == _confirmNoButton) ShowMainPanel();
        }

        // ---- Options ----

        private static bool CanRestart() =>
            SessionManager.IsHost
            && Session != null
            && Session.CurrentBundle != null
            && GameModeBase.Current != null
            && GameModeBase.Current.SupportsRestart;

        private void OnSettings()
        {
            if (_settingsOpen)
                return;

            _settingsOpen = true;
            SetVisible(_mainPanel, false);
            SettingsWindow.Instance.Open(_owner);
        }

        private void OnSettingsClosed()
        {
            if (!_settingsOpen)
                return; // opened by someone else (e.g. the main menu)

            _settingsOpen = false;
            _settingsClosedFrame = Time.frameCount;
            _heldNavigateDirection = 0;

            if (IsOpen)
                ShowMainPanel();
        }

        private void OnRestart()
        {
            if (!CanRestart())
                return;

            ShowConfirm("Restart the game? Progress in this round will be lost for everyone.", () => Session.RestartGame());
        }

        private void OnReturnToLobby()
        {
            string message = SessionManager.IsHost
                ? "Return everyone to the lobby?"
                : "Leave this game and return to the lobby?";
            ShowConfirm(message, () => Session.ReturnToLobby());
        }

        private void OnReturnToMainMenu()
        {
            string message = SessionManager.IsHost
                ? "End the session for everyone and return to the main menu?"
                : "Leave this game and return to the main menu?";
            ShowConfirm(message, () => Session.ReturnToMainMenu());
        }

        private void OnConfirmYes()
        {
            Action action = _pendingConfirmAction;
            Close(); // restores input and unpauses before the session tears scenes down

            if (Session == null)
            {
                Debug.LogError($"{nameof(PlayerMenuController)}: no {nameof(SessionManager)} - cannot leave the game.", this);
                return;
            }

            action?.Invoke();
        }

        private static void SetVisible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        // Static state survives entering play mode when domain reload is disabled - start clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsOpen = false;
            OpenChanged = null;
        }
    }
}
