using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Content;
using Fate.Systems.Game;
using Fate.Systems.Player;
using Fate.Systems.Utilities;
using FishNet;
using FishNet.Connection;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.Lobby
{
    /// <summary>
    /// Pre-game lobby screen. Showing it never itself starts a connection - that's deliberately
    /// deferred until the player presses Start Hosting or Join (see <see cref="OnStartHostingClicked"/>/
    /// <see cref="OnJoinClicked"/>), so opening this screen is purely a UI transition.
    ///
    /// Three panels, exactly one visible at a time (see <see cref="ShowModeSelect"/>/
    /// <see cref="ShowHostPanel"/>/<see cref="ShowJoinPanel"/>):
    /// - mode-select-panel: the first thing shown - pick Host or Join.
    /// - host-panel: unchanged from before Join existed - lists who's connected grouped by
    ///   connection (see <see cref="PartyRosterService"/>) and lets the host pick a
    ///   <see cref="ContentBundle"/> to launch everyone into via <see cref="SessionManager.StartGame"/>.
    /// - join-panel: an IP field plus a live list of LAN hosts (see
    ///   <see cref="SessionManager.StartDiscoveryListening"/>) - picking a row fills the field.
    ///   Join becomes Leave once connected; Leave (or Back) tears the connection back down via
    ///   <see cref="SessionManager.LeaveLobby"/> and returns to the idle join state.
    ///
    /// Lives in its own "lobby" content scene, loaded/unloaded as a <see cref="ContentBundle"/> by
    /// <see cref="ContentSceneManager"/> - e.g. when Play is clicked in the main menu. Loading and
    /// unloading the scene is what shows/hides this screen; there's no explicit Show()/Hide() here.
    ///
    /// Both host-panel and join-panel also carry a pawn picker (one dropdown per logged-in local
    /// player, see <see cref="RefreshPawnSelectors"/>). The pick is saved on the player's
    /// <see cref="PlayerProfile"/>, sent with the connection's identity, and re-sent whenever it
    /// changes while connected (<see cref="SessionManager.ResendLocalIdentity"/>), so the host's
    /// roster - and the GameMode that spawns from it - always has each player's latest choice.
    ///
    /// Mode select's own Back button loads <see cref="mainMenuBundle"/>; the host/join panels'
    /// Back buttons stop hosting/leave (if active) and return to mode select instead.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class LobbyUIController : PersistentSingleton<LobbyUIController>
    {
        [Tooltip("Loaded via ContentSceneManager when Back to Main Menu is pressed.")]
        [SerializeField] private ContentBundle mainMenuBundle;

        [Tooltip("Lists the gameplay bundles shown in the host panel's content dropdown, in order.")]
        [SerializeField] private ContentCatalog contentCatalog;

        private VisualElement _root;
        private VisualElement _modeSelectPanel;
        private VisualElement _hostPanel;
        private VisualElement _joinPanel;

        // Mode select
        private Button _modeHostButton;
        private Button _modeJoinButton;
        private Button _modeSelectBackButton;

        // Host panel
        private VisualElement _playerList;
        private Button _startHostingButton;
        private Button _stopHostingButton;
        private Button _startGameButton;
        private Button _hostBackButton;
        private DropdownField _contentBundleDropdown;
        private VisualElement _hostPawnSelect;

        // Join panel
        private TextField _joinIpField;
        private Label _joinStatusLabel;
        private VisualElement _hostedGamesList;
        private Button _joinButton;
        private Button _leaveButton;
        private Button _joinBackButton;
        private VisualElement _joinPawnSelect;

        private readonly List<ContentBundle> _availableBundles = new();

        private bool _isHosting;
        private bool _isJoined;

        private static SessionManager Session => SessionManager.Instance;

        protected override void Awake()
        {
            base.Awake();
            if (Instance != this)
                return; // duplicate instance - base.Awake() already queued it for Destroy()

            CacheElements();
        }

        private void CacheElements()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;

            _modeSelectPanel = _root.Q("mode-select-panel");
            _hostPanel = _root.Q("host-panel");
            _joinPanel = _root.Q("join-panel");

            _modeHostButton = _root.Q<Button>("mode-host-button");
            _modeJoinButton = _root.Q<Button>("mode-join-button");
            _modeSelectBackButton = _root.Q<Button>("mode-select-back-button");

            _playerList = _root.Q("player-list");
            _startHostingButton = _root.Q<Button>("start-hosting-button");
            _stopHostingButton = _root.Q<Button>("stop-hosting-button");
            _startGameButton = _root.Q<Button>("start-game-button");
            _hostBackButton = _root.Q<Button>("host-back-button");
            _contentBundleDropdown = _root.Q<DropdownField>("content-bundle-dropdown");
            _hostPawnSelect = _root.Q("host-pawn-select");

            _joinIpField = _root.Q<TextField>("join-ip-field");
            _joinStatusLabel = _root.Q<Label>("join-status-label");
            _hostedGamesList = _root.Q("hosted-games-list");
            _joinButton = _root.Q<Button>("join-button");
            _leaveButton = _root.Q<Button>("leave-button");
            _joinBackButton = _root.Q<Button>("join-back-button");
            _joinPawnSelect = _root.Q("join-pawn-select");
        }

        private void OnEnable()
        {
            if (_root == null)
                return; // duplicate instance being destroyed - Awake() bailed before querying elements

            // UIDocument rebuilds its visual tree from the source UXML whenever this GameObject is
            // disabled and re-enabled, discarding any runtime style changes (e.g. panel visibility,
            // SetHosting/SetJoined toggles below) and leaving every panel at its UXML-default visible
            // state. Re-querying here keeps our cached references pointed at the live tree, and
            // reapplying state below restores whatever should actually be showing instead of that
            // default.
            CacheElements();

            _modeHostButton.clicked += OnModeHostClicked;
            _modeJoinButton.clicked += OnModeJoinClicked;
            _modeSelectBackButton.clicked += OnModeSelectBackClicked;

            _startHostingButton.clicked += OnStartHostingClicked;
            _stopHostingButton.clicked += OnStopHostingClicked;
            _startGameButton.clicked += OnStartGameClicked;
            _hostBackButton.clicked += OnHostBackClicked;

            _joinButton.clicked += OnJoinClicked;
            _leaveButton.clicked += OnLeaveClicked;
            _joinBackButton.clicked += OnJoinBackClicked;

            SubscribeToSessionEvents();

            // The lobby scene is reloaded fresh when a game returns everyone here (see
            // SessionManager.ReturnToLobby) while the connection is still up - take hosting/joined
            // state from the network rather than this new instance's defaults.
            _isHosting = InstanceFinder.IsServerStarted;
            _isJoined = !_isHosting && InstanceFinder.IsClientStarted;
            if (_isHosting)
                SubscribeToRoster();

            RefreshContentBundleDropdown();
            SetHosting(_isHosting);
            SetJoined(_isJoined);

            if (_isHosting)
            {
                ShowHostPanel();
                RefreshPlayerList(); // rebuild rows into the freshly-cloned player-list container
            }
            else if (_isJoined)
            {
                ShowJoinPanel();
            }
            else
            {
                _playerList.Clear();
                ShowModeSelect();
            }
        }

        private void OnDisable()
        {
            if (_root == null)
                return;

            _modeHostButton.clicked -= OnModeHostClicked;
            _modeJoinButton.clicked -= OnModeJoinClicked;
            _modeSelectBackButton.clicked -= OnModeSelectBackClicked;

            _startHostingButton.clicked -= OnStartHostingClicked;
            _stopHostingButton.clicked -= OnStopHostingClicked;
            _startGameButton.clicked -= OnStartGameClicked;
            _hostBackButton.clicked -= OnHostBackClicked;

            _joinButton.clicked -= OnJoinClicked;
            _leaveButton.clicked -= OnLeaveClicked;
            _joinBackButton.clicked -= OnJoinBackClicked;

            UnsubscribeFromRoster();
            UnsubscribeFromSessionEvents();
        }

        // ---- Panel switching ----

        private void ShowModeSelect()
        {
            SetVisible(_modeSelectPanel, true);
            SetVisible(_hostPanel, false);
            SetVisible(_joinPanel, false);
        }

        private void ShowHostPanel()
        {
            SetVisible(_modeSelectPanel, false);
            SetVisible(_hostPanel, true);
            SetVisible(_joinPanel, false);
            RefreshPawnSelectors();
        }

        private void ShowJoinPanel()
        {
            SetVisible(_modeSelectPanel, false);
            SetVisible(_hostPanel, false);
            SetVisible(_joinPanel, true);
            RefreshPawnSelectors();

            if (!_isJoined)
            {
                Session.StartDiscoveryListening();
                RefreshHostedGamesList();
            }
        }

        private void OnModeHostClicked() => ShowHostPanel();

        private void OnModeJoinClicked() => ShowJoinPanel();

        private void OnModeSelectBackClicked() => ContentSceneManager.LoadBundle(mainMenuBundle);

        // ---- Host panel ----

        private void OnStartHostingClicked()
        {
            Session.StartHost();
            SubscribeToRoster();
            SetHosting(true);
            RefreshPlayerList();
        }

        private void OnStopHostingClicked() => StopHosting();

        private void StopHosting()
        {
            Session.LeaveLobby();
            UnsubscribeFromRoster();
            SetHosting(false);
            _playerList.Clear();
        }

        private void OnHostBackClicked()
        {
            if (_isHosting)
                StopHosting();

            ShowModeSelect();
        }

        private void SetHosting(bool hosting)
        {
            _isHosting = hosting;
            SetVisible(_startHostingButton, !hosting);
            SetVisible(_stopHostingButton, hosting);
            SetVisible(_startGameButton, hosting); // nothing to load scenes into without a running server
        }

        private void SubscribeToRoster()
        {
            if (PartyRosterService.Instance == null)
                return;

            PartyRosterService.Instance.RosterReceived += OnRosterChanged;
            PartyRosterService.Instance.RosterRemoved += OnRosterRemoved;
        }

        private void UnsubscribeFromRoster()
        {
            if (PartyRosterService.Instance == null)
                return;

            PartyRosterService.Instance.RosterReceived -= OnRosterChanged;
            PartyRosterService.Instance.RosterRemoved -= OnRosterRemoved;
        }

        private void OnRosterChanged(NetworkConnection conn, PartyRosterService.ConnectionRoster roster) => RefreshPlayerList();

        private void OnRosterRemoved(NetworkConnection conn) => RefreshPlayerList();

        // Full rebuild on every change rather than incremental patching - same idiom as
        // MainMenuFlowController.RefreshProfileList. The roster list is small (a handful of
        // connections at most), so this is cheap.
        private void RefreshPlayerList()
        {
            _playerList.Clear();

            if (PartyRosterService.Instance == null)
                return;

            foreach (KeyValuePair<NetworkConnection, PartyRosterService.ConnectionRoster> pair in PartyRosterService.Instance.AllRosters)
                _playerList.Add(BuildConnectionGroup(pair.Key, pair.Value));
        }

        // One group per connection: an IP + Kick header (kicking drops the whole connection, taking
        // every local player it declared with it - PartyRosterService.RosterRemoved then refreshes
        // this list the same way a voluntary disconnect would), then one label per local player.
        // No Kick button for the host's own loopback connection - disconnecting yourself as host
        // would just tear down the server out from under everyone else.
        private VisualElement BuildConnectionGroup(NetworkConnection conn, PartyRosterService.ConnectionRoster roster)
        {
            var group = new VisualElement();
            group.AddToClassList("connection-group");

            var header = new VisualElement();
            header.AddToClassList("connection-group__header");

            var ipLabel = new Label(conn.GetAddress());
            ipLabel.AddToClassList("connection-group__ip");
            header.Add(ipLabel);

            if (!conn.IsLocalClient)
            {
                var kickButton = new Button(() => OnKickClicked(conn)) { text = "Kick" };
                kickButton.AddToClassList("connection-group__kick-button");
                header.Add(kickButton);
            }

            group.Add(header);

            foreach (LocalPlayerEntry entry in roster.LocalPlayers)
            {
                var row = new VisualElement();
                row.AddToClassList("player-entry");

                row.Add(new Label(entry.DisplayName));

                var pawnLabel = new Label(PawnCatalog.TryGet(entry.PawnId, out PawnCatalog.Entry pawn) ? pawn.DisplayName : DefaultPawnChoice);
                pawnLabel.AddToClassList("player-entry__pawn");
                row.Add(pawnLabel);

                group.Add(row);
            }

            return group;
        }

        private void OnKickClicked(NetworkConnection conn) => conn.Disconnect(true);

        private void RefreshContentBundleDropdown()
        {
            _availableBundles.Clear();
            if (contentCatalog != null)
                _availableBundles.AddRange(contentCatalog.PlayableBundles.Where(b => b != null));
            else
                Debug.LogError($"{nameof(LobbyUIController)}: no {nameof(ContentCatalog)} assigned - no content bundles to choose from.", this);

            _contentBundleDropdown.choices = _availableBundles.Select(b => b.name).ToList();
            _contentBundleDropdown.index = _availableBundles.Count > 0 ? 0 : -1;
        }

        private void OnStartGameClicked()
        {
            int index = _contentBundleDropdown.index;
            if (index < 0 || index >= _availableBundles.Count)
            {
                Debug.LogWarning($"{nameof(LobbyUIController)}: no content bundle selected - cannot start the game.", this);
                return;
            }

            Session.StartGame(_availableBundles[index]);
        }

        // ---- Pawn select (shared by host and join panels) ----

        /// <summary>First dropdown choice - "no preference", leaving the pick to the GameMode's default pawn.</summary>
        private const string DefaultPawnChoice = "Default";

        // Both panels get the same rows; only one panel is ever visible, so rebuilding both on each
        // panel switch keeps them in sync without cross-wiring the two sets of dropdowns.
        private void RefreshPawnSelectors()
        {
            BuildPawnSelector(_hostPawnSelect);
            BuildPawnSelector(_joinPawnSelect);
        }

        private void BuildPawnSelector(VisualElement container)
        {
            container.Clear();

            IReadOnlyList<PlayerProfile> profiles = ProfileManager.Instance != null
                ? ProfileManager.Instance.LoggedInProfiles
                : null;

            if (profiles == null || profiles.Count == 0)
            {
                var empty = new Label("No players logged in.");
                empty.AddToClassList("pawn-select__empty");
                container.Add(empty);
                return;
            }

            var choices = new List<string> { DefaultPawnChoice };
            choices.AddRange(PawnCatalog.All.Select(p => p.DisplayName));

            foreach (PlayerProfile profile in profiles)
            {
                var dropdown = new DropdownField(profile.PlayerId.Tag, choices, 0);
                dropdown.AddToClassList("pawn-select__dropdown");

                // +1 for the leading Default entry; an unknown/removed pawn id also lands on Default.
                int selected = PawnCatalog.IndexOf(profile.PawnId);
                dropdown.SetValueWithoutNotify(choices[selected + 1]);

                dropdown.RegisterValueChangedCallback(_ => OnPawnSelected(profile, dropdown.index));
                container.Add(dropdown);
            }
        }

        private static void OnPawnSelected(PlayerProfile profile, int choiceIndex)
        {
            int pawnIndex = choiceIndex - 1;
            profile.PawnId = pawnIndex >= 0 && pawnIndex < PawnCatalog.All.Count
                ? PawnCatalog.All[pawnIndex].Id
                : string.Empty;

            ProfileManager.Instance.SaveProfile(profile);
            Session.ResendLocalIdentity();
        }

        // ---- Join panel ----

        private void OnJoinClicked()
        {
            string address = _joinIpField.value?.Trim();
            if (string.IsNullOrEmpty(address))
            {
                Debug.LogWarning($"{nameof(LobbyUIController)}: enter an IP address before joining.", this);
                return;
            }

            _joinButton.SetEnabled(false);
            SetJoinStatus("Connecting...");
            Session.JoinHost(address);
        }

        private void OnLeaveClicked()
        {
            Session.LeaveLobby();
            SetJoined(false);
            SetJoinStatus(string.Empty);
            Session.StartDiscoveryListening(); // back to browsing - resume live LAN discovery
            RefreshHostedGamesList();
        }

        // Also doubles as "cancel" (if a connection attempt is still in flight) and as the ordinary
        // idle-state Back - LeaveLobby/StopConnection are safe to call even when nothing is connected
        // yet, so one path covers idle, connecting, and joined.
        private void OnJoinBackClicked()
        {
            Session.LeaveLobby();
            SetJoined(false);
            SetJoinStatus(string.Empty);
            Session.StopDiscoveryListening();
            ShowModeSelect();
        }

        private void SubscribeToSessionEvents()
        {
            if (Session == null)
                return;

            Session.JoinSucceeded += OnJoinSucceeded;
            Session.JoinFailed += OnJoinFailed;
            Session.DiscoveredHostsChanged += OnDiscoveredHostsChanged;
        }

        private void UnsubscribeFromSessionEvents()
        {
            if (Session == null)
                return;

            Session.JoinSucceeded -= OnJoinSucceeded;
            Session.JoinFailed -= OnJoinFailed;
            Session.DiscoveredHostsChanged -= OnDiscoveredHostsChanged;
        }

        private void OnJoinSucceeded()
        {
            Session.StopDiscoveryListening(); // no need to keep browsing for other hosts once connected to one
            SetJoined(true);
            SetJoinStatus(string.Empty);
        }

        private void OnJoinFailed(string reason)
        {
            Debug.LogWarning($"{nameof(LobbyUIController)}: join failed - {reason}", this);
            SetJoinStatus(reason);
            _joinButton.SetEnabled(true);
        }

        private void SetJoined(bool joined)
        {
            _isJoined = joined;
            SetVisible(_joinIpField, !joined);
            SetVisible(_hostedGamesList, !joined);
            SetVisible(_joinButton, !joined);
            SetVisible(_leaveButton, joined);

            if (!joined)
                _joinButton.SetEnabled(true); // reset from a prior "Connecting..." disable
        }

        private void SetJoinStatus(string message) => _joinStatusLabel.text = message;

        private void OnDiscoveredHostsChanged() => RefreshHostedGamesList();

        // Same idiom as MainMenuFlowController.RefreshProfileSelectList: one row per entry, each a
        // plain Button so clicking it is the selection gesture - here, filling the IP field rather
        // than logging in.
        private void RefreshHostedGamesList()
        {
            _hostedGamesList.Clear();

            foreach (SessionManager.DiscoveredHost host in Session.DiscoveredHosts)
            {
                var button = new Button { text = host.HostTag };
                button.AddToClassList("menu-button");
                button.clicked += () => _joinIpField.value = host.Address;
                _hostedGamesList.Add(button);
            }
        }

        private static void SetVisible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
