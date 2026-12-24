using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Content;
using Fate.Systems.Game;
using Fate.Systems.InputActions;
using Fate.Systems.Player;
using Fate.Systems.PlayerConfig;
using Fate.Systems.Settings;
using Fate.Systems.Version;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.MainMenu
{
    /// <summary>
    /// Drives the three-screen main menu flow (init -> login -> main menu). Login is reused both
    /// for the mandatory first login and for adding an optional second profile from the main
    /// menu, overlaying on top of whatever is currently shown. The list of profiles logged in for
    /// this session is owned by <see cref="ProfileManager"/>, not this controller.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MainMenuFlowController : MonoBehaviour
    {
        // ProfileManager is a persistent singleton (see PersistentSingleton<T>) placed by the boot
        // sequence - it must outlive this menu's scene so Fate.Systems.Lobby.SessionManager can read
        // the same logged-in profiles later. This controller only ever reads Instance; it never
        // spawns one itself.
        private ProfileManager _profileManager;

        // Cached once in Awake rather than re-reading PlayerControllerConfigWindow.Instance in
        // OnEnable/OnDisable/OnConfigureControllersClicked: PersistentSingleton<T>.Instance nulls
        // its backing field in OnDestroy, so a second access after the real instance is torn down
        // (e.g. OnDisable firing during exit-play-mode shutdown, after the window's own OnDestroy
        // already ran) would lazily spawn a throwaway replacement GameObject with no UIDocument
        // source assigned - that one NREs in its own Awake querying for "confirm-button". Caching
        // the reference once means teardown only ever unsubscribes from the real instance (or a
        // Unity "fake null" if it's already gone, which the null-check below handles safely).
        private PlayerControllerConfigWindow _configWindow;

        // Same caching reason as _configWindow above.
        private SettingsWindow _settingsWindow;

        [Tooltip("Loaded via ContentSceneManager when Host is clicked in the main menu.")]
        [SerializeField] private ContentBundle lobbyBundle;

        private VisualElement _initScreen;
        private VisualElement _mainMenuScreen;
        private VisualElement _loginScreen;
        private VisualElement _profileSelectList;
        private VisualElement _profileList;

        private Button _joinButton;
        private Button _addProfileButton;
        private Button _createProfileButton;
        private Button _loginCancelButton;
        //private Button _modeQuickPlayButton;
        //private Button _modeCustomMatchButton;
        private Button _playButton;
        //private Button _joinPartyButton;
        private Button _configureControllersButton;
        private Button _settingsButton;
        private Button _creditsButton;
        private Button _backToTitleButton;
        private TextField _newProfileNameField;

        private bool _isFirstLogin;
        private bool _settingsOpen;

        private void Awake()
        {
            _profileManager = ProfileManager.Instance;
            _configWindow = PlayerControllerConfigWindow.Instance;
            _settingsWindow = SettingsWindow.Instance;

            VisualElement root = GetComponent<UIDocument>().rootVisualElement;

            _initScreen = root.Q("init-screen");
            _mainMenuScreen = root.Q("main-menu-screen");
            _loginScreen = root.Q("login-screen");
            _profileSelectList = root.Q("profile-select-list");
            _profileList = root.Q("profile-list");

            _joinButton = root.Q<Button>("join-button");
            _addProfileButton = root.Q<Button>("add-profile-button");
            _createProfileButton = root.Q<Button>("create-profile-button");
            _loginCancelButton = root.Q<Button>("login-cancel-button");
            //_modeQuickPlayButton = root.Q<Button>("mode-quickplay-button");
            //_modeCustomMatchButton = root.Q<Button>("mode-custommatch-button");
            _playButton = root.Q<Button>("play-button");
            //_joinPartyButton = root.Q<Button>("mode-join-button");
            _configureControllersButton = root.Q<Button>("configure-controllers-button");
            _settingsButton = root.Q<Button>("settings-button");
            _creditsButton = root.Q<Button>("credits-button");
            _backToTitleButton = root.Q<Button>("back-to-title-button");
            _newProfileNameField = root.Q<TextField>("new-profile-name-field");

            // Sits on screen-root, outside the three screens, so it stays visible on the title
            // screen, login and main menu alike.
            root.Q<Label>("version-label").text = BuildVersion.Text;
        }

        private void OnEnable()
        {
            _joinButton.clicked += OnJoinClicked;
            _addProfileButton.clicked += OnAddProfileClicked;
            _createProfileButton.RegisterCallback<ClickEvent>(OnCreateProfileClicked);
            _loginCancelButton.clicked += OnLoginCancelClicked;
            //_modeQuickPlayButton.clicked += () => Debug.Log("Quick Play - not yet implemented.");
            //_modeCustomMatchButton.clicked += () => Debug.Log("Custom Match - not yet implemented.");
            _playButton.clicked += OnPlayClicked;
            //_joinPartyButton.clicked += () => Debug.Log("Join - not yet implemented.");
            _configureControllersButton.clicked += OnConfigureControllersClicked;
            _settingsButton.clicked += OnSettingsClicked;
            _creditsButton.clicked += () => Debug.Log("Credits - not yet implemented.");
            _backToTitleButton.clicked += OnBackToTitleClicked;
            _configWindow.Closed += OnConfigureControllersClosed;
            _settingsWindow.Closed += OnSettingsClosed;

            // ProfileManager is a persistent singleton (see its field declaration above) - any
            // profiles logged in earlier this session (e.g. before a Host -> Back to Main Menu
            // round trip, which reloads this scene and re-runs OnEnable) are still logged in, so
            // skip straight past the mandatory first-login screen instead of asking again.
            if (_profileManager.LoggedInProfiles.Count > 0)
            {
                RefreshProfileList();
                SetVisible(_initScreen, false);
                SetVisible(_mainMenuScreen, true);
                SetVisible(_loginScreen, false);
            }
            else
            {
                SetVisible(_initScreen, true);
                SetVisible(_mainMenuScreen, false);
                SetVisible(_loginScreen, false);
            }
        }

        private void OnDisable()
        {
            _joinButton.clicked -= OnJoinClicked;
            _addProfileButton.clicked -= OnAddProfileClicked;
            _createProfileButton.UnregisterCallback<ClickEvent>(OnCreateProfileClicked);
            _loginCancelButton.clicked -= OnLoginCancelClicked;
            _playButton.clicked -= OnPlayClicked;
            _configureControllersButton.clicked -= OnConfigureControllersClicked;
            _settingsButton.clicked -= OnSettingsClicked;
            _backToTitleButton.clicked -= OnBackToTitleClicked;

            if (_configWindow != null)
                _configWindow.Closed -= OnConfigureControllersClosed;

            if (_settingsWindow != null)
            {
                _settingsWindow.Closed -= OnSettingsClosed;
                if (_settingsOpen)
                    _settingsWindow.Close(); // e.g. the scene unloading while it's open
                _settingsOpen = false;
            }
        }

        private void OnJoinClicked()
        {
            SetVisible(_initScreen, false);
            OpenLogin(isFirstLogin: true);
        }

        // Logs every profile out and drops their per-player controllers, then returns to the
        // "Press to Join" screen so the session starts over from the mandatory first login.
        private void OnBackToTitleClicked()
        {
            foreach (PlayerProfile profile in _profileManager.LoggedInProfiles.ToList())
                RemovePlayer(profile, refresh: false);

            ShowTitle();
        }

        private void ShowTitle()
        {
            _profileList.Clear();
            SetVisible(_mainMenuScreen, false);
            SetVisible(_loginScreen, false);
            SetVisible(_initScreen, true);
            _joinButton.Focus();
        }

        // Logs a single profile out and despawns its controller (if any). Removing the last player
        // falls back to the title screen, since the main menu assumes at least one is logged in.
        private void RemovePlayer(PlayerProfile profile, bool refresh = true)
        {
            PlayerControllerManager.Instance.DespawnController(profile.PlayerId);
            _profileManager.LogOut(profile);

            if (!refresh)
                return;

            if (_profileManager.LoggedInProfiles.Count == 0)
                ShowTitle();
            else
                RefreshProfileList();
        }

        private void OnAddProfileClicked()
        {
            OpenLogin(isFirstLogin: false);
        }

        // Same input-isolation concern as OnConfigureControllersClicked below: the main-menu screen's
        // buttons stay in UI Toolkit's focus/navigation ring unless hidden, so gamepad up/down meant
        // for the login screen was also reaching them underneath. Hiding covers both the mandatory
        // first login (already hidden via the init screen, this is a no-op there) and add-profile.
        private void OpenLogin(bool isFirstLogin)
        {
            _isFirstLogin = isFirstLogin;
            SetVisible(_mainMenuScreen, false);
            SetVisible(_loginCancelButton, !isFirstLogin);
            RefreshProfileSelectList();
            SetVisible(_loginScreen, true);
        }

        private void OnLoginCancelClicked()
        {
            SetVisible(_loginScreen, false);
            SetVisible(_mainMenuScreen, true);
        }

        // PlayerControllerConfigWindow is its own persistent singleton (see PersistentSingleton<T>) -
        // _configWindow was cached from Instance once in Awake (see its field declaration for why).
        //
        // The main-menu screen is hidden (not just left underneath) while the config window is open:
        // its buttons stay visible-and-focusable via UI Toolkit's default navigation/Submit handling
        // otherwise, so keyboard/gamepad input meant for the config window was also reaching this
        // screen's buttons at the same time. Hiding it removes it from the focus ring entirely.
        private void OnConfigureControllersClicked()
        {
            SetVisible(_mainMenuScreen, false);
            _configWindow.Show();
        }

        private void OnConfigureControllersClosed()
        {
            SetVisible(_mainMenuScreen, true);
            RefreshProfileList(); // device assignments may have just changed - refresh the per-player device labels
        }

        // Hidden underneath for the same focus-ring reason as OnConfigureControllersClicked. The
        // settings window is driven by the global controller here - any device can navigate it,
        // since nobody is in a game yet.
        private void OnSettingsClicked()
        {
            _settingsOpen = true;
            SetVisible(_mainMenuScreen, false);
            _settingsWindow.Open(PlayerControllerManager.Instance.GlobalController);
        }

        private void OnSettingsClosed()
        {
            // The pause menu opens the same window - only react when this screen opened it.
            if (!_settingsOpen)
                return;

            _settingsOpen = false;
            SetVisible(_mainMenuScreen, true);
        }

        // The lobby is its own content scene now (see ContentBundle / ContentSceneManager) - loading
        // it unloads this main menu scene along with it, so there's no need to hide this screen or
        // restore it later the way OnConfigureControllersClicked does for the (same-scene) config
        // window; returning to the main menu is just another ContentSceneManager.LoadBundle call,
        // made by LobbyUIController.OnBackClicked.
        private void OnPlayClicked()
        {
            ContentSceneManager.LoadBundle(lobbyBundle);
        }

        private void OnCreateProfileClicked(ClickEvent evt)
        {
            string displayName = _newProfileNameField.value?.Trim();
            if (string.IsNullOrEmpty(displayName))
            {
                Debug.LogWarning($"{nameof(MainMenuFlowController)}: enter a name before creating a profile.");
                return;
            }

            PlayerProfile profile = _profileManager.CreateProfile(displayName);
            _newProfileNameField.value = string.Empty;
            LoginProfile(profile, evt.pointerType == UnityEngine.UIElements.PointerType.mouse);
        }

        private void RefreshProfileSelectList()
        {
            _profileSelectList.Clear();

            IEnumerable<PlayerProfile> selectable = _profileManager.LoadProfiles()
                .Where(saved => _profileManager.LoggedInProfiles.All(loggedIn => loggedIn.PlayerId != saved.PlayerId));

            foreach (PlayerProfile profile in selectable)
            {
                var button = new Button { text = profile.PlayerId.Tag };
                button.AddToClassList("menu-button");
                button.RegisterCallback<ClickEvent>(evt => LoginProfile(profile, evt.pointerType == UnityEngine.UIElements.PointerType.mouse));
                _profileSelectList.Add(button);
            }
        }

        // viaMouse comes from the ClickEvent that triggered this login (see RefreshProfileSelectList/
        // OnCreateProfileClicked) rather than Button.clicked, since clicked also fires for keyboard/
        // gamepad Submit and can't tell devices apart.
        //
        // A mouse click means the player skipped PlayerControllerConfigWindow's device-claim screen
        // entirely, so - for the mandatory first login only, not a second/third profile added later
        // via OnAddProfileClicked - default them onto a keyboard-bound PlayerController so Host/Join
        // work immediately without forcing a trip through that screen. Still just a starting point:
        // opening Configure Controllers and confirming a different layout despawns and replaces every
        // per-player controller as normal (see PlayerControllerConfigWindow.OnConfirmClicked).
        private void LoginProfile(PlayerProfile profile, bool viaMouse)
        {
            _profileManager.LogIn(profile);

            if (viaMouse && _isFirstLogin && !PlayerControllerManager.Instance.TryGetController(profile.PlayerId, out _))
                PlayerControllerManager.Instance.SpawnController(profile.PlayerId, InputDevice.Keyboard);

            RefreshProfileList();
            SetVisible(_loginScreen, false);
            SetVisible(_mainMenuScreen, true);
        }

        // Shows each logged-in profile's tag, plus - if PlayerControllerManager currently has a
        // spawned, non-global PlayerController owned by that profile (i.e. the player went through
        // PlayerControllerConfigWindow and confirmed a device for them) - the device it's bound to.
        // Profiles that haven't been assigned a controller yet just show their tag alone.
        private void RefreshProfileList()
        {
            _profileList.Clear();

            IReadOnlyList<PlayerController> activeControllers = PlayerControllerManager.Instance.ActiveControllers;

            foreach (PlayerProfile profile in _profileManager.LoggedInProfiles)
            {
                var entry = new VisualElement();
                entry.AddToClassList("profile-entry");

                var nameLabel = new Label(profile.PlayerId.Tag);
                nameLabel.AddToClassList("profile-entry__name");
                entry.Add(nameLabel);

                PlayerController controller = activeControllers
                    .FirstOrDefault(c => c.OwnerPlayerId == profile.PlayerId);

                if (controller != null && controller.TargetDevice.HasValue)
                {
                    var deviceLabel = new Label(controller.TargetDevice.Value.ToString());
                    deviceLabel.AddToClassList("profile-entry__device");
                    entry.Add(deviceLabel);
                }

                var removeButton = new Button(() => RemovePlayer(profile)) { text = "X", tooltip = "Remove player" };
                removeButton.AddToClassList("profile-entry__remove");
                entry.Add(removeButton);

                _profileList.Add(entry);
            }
        }

        private static void SetVisible(VisualElement element, bool visible)
        {
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
