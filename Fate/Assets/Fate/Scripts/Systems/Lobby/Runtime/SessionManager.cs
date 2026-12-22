using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Fate.Systems.Content;
using Fate.Systems.Game;
using Fate.Systems.Player;
using FishNet;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;

namespace Fate.Systems.Lobby
{
    /// <summary>
    /// Lives alongside FishNet's NetworkManager in the Lobby content scene. Never connects
    /// on its own - lobby UI calls these explicitly once the player chooses to host or join.
    /// </summary>
    public class SessionManager : MonoBehaviour
    {
        /// <summary>One entry in <see cref="DiscoveredHosts"/> - a host found via LAN broadcast discovery.</summary>
        public readonly struct DiscoveredHost
        {
            public readonly string HostTag;
            public readonly string Address;

            public DiscoveredHost(string hostTag, string address)
            {
                HostTag = hostTag;
                Address = address;
            }
        }

        private class DiscoveredHostEntry
        {
            public string HostTag;
            public float LastSeenTime;
        }

        // Separate from Tugboat's own game port (configured on the NetworkManager prefab) - this is
        // purely a "who's out there" beacon, unrelated to the FishNet connection itself.
        private const int DiscoveryPort = 7771;
        private const string DiscoveryMagic = "FATE_LOBBY_V1";
        private const float DiscoveryBroadcastIntervalSeconds = 1f;
        // Must outlast a couple of missed broadcasts (e.g. a dropped packet) without flickering a
        // still-live host out of the list, but still disappear promptly once a host actually stops.
        private const float DiscoveryStaleTimeoutSeconds = 3f;
        private const float JoinTimeoutSeconds = 5f;

        [Tooltip("Spawned as the GameMode when a bundle passed to StartGame has no GameModePrefab of its own - a bare GameModeBase with no gameplay-specific overrides, so pawns still spawn for bundles that don't need a custom GameMode.")]
        [SerializeField] private GameModeBase defaultGameModePrefab;

        [Tooltip("Loaded locally by ReturnToMainMenu, and on a client whose host ended the session while it was in a game.")]
        [SerializeField] private ContentBundle mainMenuBundle;

        [Tooltip("Loaded locally on every peer by ReturnToLobby (and on a client that leaves a game for the lobby on its own).")]
        [SerializeField] private ContentBundle lobbyBundle;

        private static SessionManager instance;

        /// <summary>The live instance, for UI (e.g. <see cref="Fate.Systems.Lobby.LobbyUIController"/>) that drives hosting/joining/starting the game.</summary>
        public static SessionManager Instance => instance;

        /// <summary>The bundle StartGame is currently loading, consumed by HandleLoadEnd once that load finishes server-side. Null whenever no gameplay load is in flight.</summary>
        private ContentBundle _pendingBundle;

        /// <summary>The bundle most recently requested via StartGame, so a later call knows what to unload first. Null until StartGame has been called at least once this session.</summary>
        private ContentBundle _currentBundle;

        /// <summary>
        /// Names of the FishNet global (gameplay) scenes currently loaded on this peer, tracked on
        /// host and clients alike from load/unload events. Unlike <see cref="_currentBundle"/>
        /// (host-only), this lets a client clean up its own gameplay scenes when it leaves or the
        /// host ends the session.
        /// </summary>
        private readonly HashSet<string> _gameplaySceneNames = new();

        /// <summary>The bundle the host most recently started, or null. Host-only - always null on a pure client.</summary>
        public ContentBundle CurrentBundle => _currentBundle;

        /// <summary>True while this peer has gameplay scenes loaded.</summary>
        public bool IsInGame => _gameplaySceneNames.Count > 0;

        /// <summary>True when this peer is the host (runs the server).</summary>
        public static bool IsHost => InstanceFinder.IsServerStarted;

        /// <summary>
        /// True when every player in the session is on this machine: offline, or hosting with no
        /// connection but the host's own loopback client. Only then may the game be paused - a
        /// remote peer's simulation can't be stopped from here.
        /// </summary>
        public static bool AllPlayersLocal =>
            InstanceFinder.IsServerStarted
                ? InstanceFinder.ServerManager.Clients.Count <= 1
                : !InstanceFinder.IsClientStarted;

        // ---- Join feedback ----

        /// <summary>Raised when a JoinHost attempt (or StartHost's own loopback connect) reaches the Started state.</summary>
        public event Action JoinSucceeded;

        /// <summary>Raised when a JoinHost attempt fails to connect (refused, or times out - see <see cref="JoinTimeoutSeconds"/>). Argument is a user-displayable reason.</summary>
        public event Action<string> JoinFailed;

        private string _pendingJoinAddress;
        private Coroutine _joinTimeoutCoroutine;

        // ---- LAN host discovery ----

        private UdpClient _broadcastClient;
        private UdpClient _discoveryListenClient;
        private readonly ConcurrentQueue<(string Address, string HostTag)> _receivedDiscoveryPackets = new();
        private readonly Dictionary<string, DiscoveredHostEntry> _discoveredHosts = new();
        private readonly List<DiscoveredHost> _discoveredHostsSnapshot = new();

        /// <summary>Every host currently heard from on the LAN, refreshed as broadcasts arrive and pruned once one goes stale. Only populated while <see cref="StartDiscoveryListening"/> is active.</summary>
        public IReadOnlyList<DiscoveredHost> DiscoveredHosts => _discoveredHostsSnapshot;

        /// <summary>Raised whenever <see cref="DiscoveredHosts"/> changes (a host appears, updates, or goes stale).</summary>
        public event Action DiscoveredHostsChanged;

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Debug.LogError($"{nameof(SessionManager)}: duplicate instance in the scene.", this);
                Destroy(this);
                return;
            }

            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        private void OnEnable()
        {
            InstanceFinder.SceneManager.OnLoadEnd += HandleLoadEnd;
            InstanceFinder.SceneManager.OnUnloadEnd += HandleUnloadEnd;
            InstanceFinder.ServerManager.OnServerConnectionState += OnServerConnectionStateForBroadcast;
            InstanceFinder.ClientManager.OnClientConnectionState += OnClientConnectionStateForSession;
            InstanceFinder.ClientManager.RegisterBroadcast<ReturnToLobbyBroadcast>(OnReturnToLobbyBroadcast);
        }

        private void OnDisable()
        {
            if (InstanceFinder.SceneManager != null)
            {
                InstanceFinder.SceneManager.OnLoadEnd -= HandleLoadEnd;
                InstanceFinder.SceneManager.OnUnloadEnd -= HandleUnloadEnd;
            }

            if (InstanceFinder.ClientManager != null)
            {
                InstanceFinder.ClientManager.OnClientConnectionState -= OnClientConnectionStateForSession;
                InstanceFinder.ClientManager.UnregisterBroadcast<ReturnToLobbyBroadcast>(OnReturnToLobbyBroadcast);
            }

            if (InstanceFinder.ServerManager != null)
                InstanceFinder.ServerManager.OnServerConnectionState -= OnServerConnectionStateForBroadcast;

            StopBroadcasting();
            StopDiscoveryListening();
        }

        // Drains discovery packets received on the background IO thread (see OnDiscoveryPacketReceived)
        // and prunes stale hosts. Only does anything while a listener is actually open.
        private void Update()
        {
            if (_discoveryListenClient == null)
                return;

            bool changed = false;

            while (_receivedDiscoveryPackets.TryDequeue(out (string Address, string HostTag) packet))
            {
                if (!_discoveredHosts.TryGetValue(packet.Address, out DiscoveredHostEntry entry))
                {
                    entry = new DiscoveredHostEntry();
                    _discoveredHosts[packet.Address] = entry;
                }

                entry.HostTag = packet.HostTag;
                entry.LastSeenTime = Time.unscaledTime;
                changed = true;
            }

            List<string> stale = null;
            foreach (KeyValuePair<string, DiscoveredHostEntry> pair in _discoveredHosts)
            {
                if (Time.unscaledTime - pair.Value.LastSeenTime > DiscoveryStaleTimeoutSeconds)
                {
                    stale ??= new List<string>();
                    stale.Add(pair.Key);
                }
            }

            if (stale != null)
            {
                foreach (string address in stale)
                    _discoveredHosts.Remove(address);
                changed = true;
            }

            if (!changed)
                return;

            _discoveredHostsSnapshot.Clear();
            foreach (KeyValuePair<string, DiscoveredHostEntry> pair in _discoveredHosts)
                _discoveredHostsSnapshot.Add(new DiscoveredHost(pair.Value.HostTag, pair.Key));

            DiscoveredHostsChanged?.Invoke();
        }

        public void StartHost()
        {
            bool serverStarted = InstanceFinder.ServerManager.StartConnection();
            bool clientStarted = InstanceFinder.ClientManager.StartConnection();
            Debug.Log($"{nameof(SessionManager)}: {nameof(StartHost)} - server start requested: {serverStarted}, loopback client start requested: {clientStarted}.", this);
            InstanceFinder.ClientManager.OnClientConnectionState += OnClientConnectionState;
        }

        public void JoinHost(string address)
        {
            _pendingJoinAddress = address;
            InstanceFinder.ClientManager.StartConnection(address);
            InstanceFinder.ClientManager.OnClientConnectionState += OnClientConnectionState;

            // Tugboat (UDP) has no connection handshake to fail fast on an unreachable address - a
            // dead IP can simply never produce a state change at all. This watchdog guarantees
            // JoinFailed still fires instead of the Join UI hanging on "Connecting..." forever.
            _joinTimeoutCoroutine = StartCoroutine(JoinTimeoutWatchdog());
        }

        private IEnumerator JoinTimeoutWatchdog()
        {
            yield return new WaitForSeconds(JoinTimeoutSeconds);

            InstanceFinder.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            InstanceFinder.ClientManager.StopConnection();
            _joinTimeoutCoroutine = null;

            Debug.LogWarning($"{nameof(SessionManager)}: {nameof(JoinHost)} timed out connecting to {_pendingJoinAddress}.", this);
            JoinFailed?.Invoke($"Timed out connecting to {_pendingJoinAddress}.");
        }

        private void StopJoinTimeoutWatchdog()
        {
            if (_joinTimeoutCoroutine == null)
                return;

            StopCoroutine(_joinTimeoutCoroutine);
            _joinTimeoutCoroutine = null;
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            Debug.Log($"{nameof(SessionManager)}: client connection state changed to {args.ConnectionState}.", this);

            if (args.ConnectionState == LocalConnectionState.Started)
            {
                InstanceFinder.ClientManager.OnClientConnectionState -= OnClientConnectionState;
                StopJoinTimeoutWatchdog();
                SendLocalIdentity();
                JoinSucceeded?.Invoke();
                return;
            }

            if (args.ConnectionState != LocalConnectionState.Stopped)
                return;

            InstanceFinder.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            StopJoinTimeoutWatchdog();
            JoinFailed?.Invoke($"Could not connect to {_pendingJoinAddress}.");
        }

        // ---- LAN host discovery ----

        /// <summary>Host-only, driven by the server's own lifecycle (see <see cref="OnServerConnectionStateForBroadcast"/>) rather than called directly - keeps broadcasting for as long as the server is up, including across StartGame's scene swap.</summary>
        private void StartBroadcasting()
        {
            if (_broadcastClient != null)
                return;

            try
            {
                _broadcastClient = new UdpClient { EnableBroadcast = true };
                InvokeRepeating(nameof(SendDiscoveryBroadcast), 0f, DiscoveryBroadcastIntervalSeconds);
            }
            catch (SocketException e)
            {
                Debug.LogError($"{nameof(SessionManager)}: failed to start LAN discovery broadcasting - {e.Message}", this);
                _broadcastClient = null;
            }
        }

        private void StopBroadcasting()
        {
            if (_broadcastClient == null)
                return;

            CancelInvoke(nameof(SendDiscoveryBroadcast));
            _broadcastClient.Close();
            _broadcastClient = null;
        }

        private void SendDiscoveryBroadcast()
        {
            string hostTag = ProfileManager.Instance.Primary != null ? ProfileManager.Instance.Primary.PlayerId.Tag : "Host";
            byte[] data = Encoding.UTF8.GetBytes($"{DiscoveryMagic}|{hostTag}");
            _broadcastClient.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }

        private void OnServerConnectionStateForBroadcast(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
                StartBroadcasting();
            else if (args.ConnectionState == LocalConnectionState.Stopped)
                StopBroadcasting();
        }

        /// <summary>Client-only. Opens a listener for host broadcasts, populating <see cref="DiscoveredHosts"/>. Safe to call repeatedly - a no-op once already listening. Call <see cref="StopDiscoveryListening"/> when the Join screen is no longer shown.</summary>
        public void StartDiscoveryListening()
        {
            if (_discoveryListenClient != null)
                return;

            try
            {
                _discoveryListenClient = new UdpClient();
                _discoveryListenClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _discoveryListenClient.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                _discoveryListenClient.BeginReceive(OnDiscoveryPacketReceived, null);
            }
            catch (SocketException e)
            {
                Debug.LogError($"{nameof(SessionManager)}: failed to start LAN discovery listening - {e.Message}", this);
                _discoveryListenClient = null;
            }
        }

        public void StopDiscoveryListening()
        {
            _discoveryListenClient?.Close();
            _discoveryListenClient = null;

            _discoveredHosts.Clear();
            _discoveredHostsSnapshot.Clear();
            while (_receivedDiscoveryPackets.TryDequeue(out _)) { }
        }

        // Runs on a background IO completion thread, not the main thread - never touch Unity APIs or
        // _discoveredHosts directly here. Queueing onto _receivedDiscoveryPackets and draining it from
        // Update() is what keeps this thread-safe.
        private void OnDiscoveryPacketReceived(IAsyncResult result)
        {
            UdpClient client = _discoveryListenClient;
            if (client == null)
                return; // stopped while this receive was in flight

            var remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);
            byte[] data;
            try
            {
                data = client.EndReceive(result, ref remoteEndPoint);
            }
            catch (ObjectDisposedException)
            {
                return; // StopDiscoveryListening closed the socket while this receive was in flight
            }
            catch (SocketException)
            {
                return;
            }

            string message = Encoding.UTF8.GetString(data);
            string[] parts = message.Split('|');
            if (parts.Length >= 2 && parts[0] == DiscoveryMagic)
                _receivedDiscoveryPackets.Enqueue((remoteEndPoint.Address.ToString(), parts[1]));

            client.BeginReceive(OnDiscoveryPacketReceived, null);
        }

        /// <summary>
        /// Announces every profile <see cref="ProfileManager"/> has logged in on this machine
        /// (see the main menu's login flow) to the server as this connection's "online presence"
        /// (see <see cref="PlayerIdentityBroadcast"/> / <see cref="PartyRosterService"/>). The
        /// (architecture-only) join lobby is what will eventually let a player pick which
        /// logged-in profile(s) to bring instead of sending all of them.
        /// </summary>
        private void SendLocalIdentity()
        {
            var localPlayers = ProfileManager.Instance.LoggedInProfiles
                .Select(p => new LocalPlayerEntry { PlayerId = p.PlayerId.Uuid, DisplayName = p.PlayerId.Tag, PawnId = p.PawnId })
                .ToArray();

            if (localPlayers.Length == 0)
            {
                Debug.LogWarning($"{nameof(SessionManager)}: no logged-in player profiles to announce - " +
                                  "log in via the main menu before connecting.", this);
                return;
            }

            InstanceFinder.ClientManager.Broadcast(new PlayerIdentityBroadcast { LocalPlayers = localPlayers });
        }

        /// <summary>
        /// Re-announces this machine's local players (e.g. after one of them picked a different
        /// pawn in the lobby) so the server's <see cref="PartyRosterService"/> roster - which is
        /// what the GameMode spawns from - stays current. No-op while not connected; the selection
        /// is sent with the initial announcement on connect anyway.
        /// </summary>
        public void ResendLocalIdentity()
        {
            if (InstanceFinder.IsClientStarted)
                SendLocalIdentity();
        }

        public void LeaveLobby()
        {
            InstanceFinder.ClientManager.StopConnection();

            if (InstanceFinder.IsServerStarted)
                InstanceFinder.ServerManager.StopConnection(sendDisconnectMessage: true);
        }

        /// <summary>
        /// Host-only. Pushes every current (and future) connection into <paramref name="bundle"/>'s
        /// scenes together. <see cref="SessionManager"/> itself lives in the persistent
        /// runtime_systems scene (not the lobby content scene), so it and the live connections
        /// survive the transition regardless; the lobby content scene each peer has loaded locally
        /// via <see cref="ContentSceneManager"/> is torn down separately, by
        /// <see cref="HandleLoadEnd"/>. Once the load finishes server-side, <see cref="HandleLoadEnd"/>
        /// also spawns the GameMode that actually puts pawns into the world - see
        /// <see cref="GameModeBase"/>.
        ///
        /// Callable more than once per session (e.g. the lobby's Start Game button, or later a
        /// level-transition trigger in gameplay) - if a bundle is already loaded, its scenes are
        /// unloaded first so everyone moves into <paramref name="bundle"/> together rather than
        /// stacking scenes on top of each other.
        /// </summary>
        public void StartGame(ContentBundle bundle)
        {
            GamePause.Resume();

            if (!InstanceFinder.IsServerStarted)
            {
                Debug.LogWarning($"{nameof(StartGame)} can only be called by the host.", this);
                return;
            }

            if (bundle == null || bundle.BaseScene == null || !bundle.BaseScene.IsAssigned)
            {
                Debug.LogError($"{nameof(SessionManager)}: {nameof(StartGame)} was passed no bundle (or a bundle with no base scene).", this);
                return;
            }

            if (_currentBundle != null)
            {
                string[] previousSceneNames = new[] { _currentBundle.BaseScene.SceneName }
                    .Concat(_currentBundle.Layers.Select(layer => layer.SceneName))
                    .ToArray();

                InstanceFinder.SceneManager.UnloadGlobalScenes(new SceneUnloadData(previousSceneNames));
            }

            string[] sceneNames = new[] { bundle.BaseScene.SceneName }
                .Concat(bundle.Layers.Select(layer => layer.SceneName))
                .ToArray();

            _pendingBundle = bundle;
            _currentBundle = bundle;

            var sceneLoadData = new SceneLoadData(sceneNames);
            InstanceFinder.SceneManager.LoadGlobalScenes(sceneLoadData);
        }

        /// <summary>
        /// Leaves the current game session entirely - stops this peer's network connection (the
        /// client half always, and the server half too if this peer is the host - same shutdown
        /// <see cref="LeaveLobby"/> does) and then unloads whatever gameplay scenes
        /// <see cref="StartGame"/> last loaded via FishNet's global scenes.
        ///
        /// That unload has to go through plain <see cref="UnityEngine.SceneManagement.SceneManager"/>
        /// rather than <c>InstanceFinder.SceneManager.UnloadGlobalScenes</c> - by this point the
        /// connection (and with it FishNet's own scene-sync machinery) has already been stopped, so
        /// there's no session left to coordinate the unload across; the scenes are just sitting
        /// there locally on this machine now and have to be cleaned up by hand.
        ///
        /// Works on host and clients alike: the scenes to unload come from
        /// <see cref="_gameplaySceneNames"/>, which every peer tracks for itself. The set is cleared
        /// before the connection stops so <see cref="OnClientConnectionStateForSession"/> treats
        /// this as an intentional leave, not the host ending the session.
        /// </summary>
        public void LeaveGame()
        {
            GamePause.Resume();

            bool wasServer = InstanceFinder.IsServerStarted;
            string[] sceneNames = _gameplaySceneNames.ToArray();
            _gameplaySceneNames.Clear();
            _currentBundle = null;
            _pendingBundle = null;

            InstanceFinder.ClientManager.StopConnection();
            if (wasServer)
                InstanceFinder.ServerManager.StopConnection(sendDisconnectMessage: true);

            if (sceneNames.Length > 0)
                StartCoroutine(UnloadScenesLocally(sceneNames));
        }

        /// <summary>
        /// Host: unloads the gameplay scenes on every peer and sends everyone back to the lobby,
        /// still connected, so the party can start another game together.
        /// Client: leaves the session on its own and returns to the lobby screen.
        /// </summary>
        public void ReturnToLobby()
        {
            GamePause.Resume();

            if (!InstanceFinder.IsServerStarted)
            {
                LeaveGame();
                ContentSceneManager.LoadBundle(lobbyBundle);
                return;
            }

            if (_currentBundle != null)
            {
                string[] sceneNames = new[] { _currentBundle.BaseScene.SceneName }
                    .Concat(_currentBundle.Layers.Select(layer => layer.SceneName))
                    .ToArray();

                InstanceFinder.SceneManager.UnloadGlobalScenes(new SceneUnloadData(sceneNames));
                _currentBundle = null;
                _pendingBundle = null;
            }

            InstanceFinder.ServerManager.Broadcast(new ReturnToLobbyBroadcast());
        }

        /// <summary>
        /// Host: ends the session for everyone (clients are disconnected and sent to their own main
        /// menu by <see cref="OnClientConnectionStateForSession"/>). Client: leaves on its own.
        /// Either way this peer then loads the main menu.
        /// </summary>
        public void ReturnToMainMenu()
        {
            LeaveGame();
            ContentSceneManager.LoadBundle(mainMenuBundle);
        }

        /// <summary>Host-only. Reloads the current bundle from scratch - see <see cref="StartGame"/>, which unloads it first.</summary>
        public void RestartGame()
        {
            if (!InstanceFinder.IsServerStarted || _currentBundle == null)
            {
                Debug.LogWarning($"{nameof(SessionManager)}: {nameof(RestartGame)} needs a host with a game running.", this);
                return;
            }

            StartGame(_currentBundle);
        }

        private void OnReturnToLobbyBroadcast(ReturnToLobbyBroadcast broadcast, Channel channel)
        {
            GamePause.Resume();
            ContentSceneManager.LoadBundle(lobbyBundle);
        }

        // Fires for every client stop. An intentional LeaveGame has already cleared
        // _gameplaySceneNames, so anything still tracked here means the host ended the session (or
        // the connection dropped) mid-game: clean up the orphaned gameplay scenes and go home.
        private void OnClientConnectionStateForSession(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState != LocalConnectionState.Stopped || _gameplaySceneNames.Count == 0)
                return;

            GamePause.Resume();
            string[] sceneNames = _gameplaySceneNames.ToArray();
            _gameplaySceneNames.Clear();
            _currentBundle = null;
            _pendingBundle = null;

            StartCoroutine(UnloadScenesLocally(sceneNames));
            ContentSceneManager.LoadBundle(mainMenuBundle);
        }

        private void HandleUnloadEnd(SceneUnloadEndEventArgs args)
        {
            foreach (UnloadedScene scene in args.UnloadedScenesV2)
                _gameplaySceneNames.Remove(scene.Name);
        }

        private static IEnumerator UnloadScenesLocally(IEnumerable<string> sceneNames)
        {
            foreach (string sceneName in sceneNames)
            {
                UnityEngine.SceneManagement.Scene scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName(sceneName);
                if (scene.IsValid())
                    yield return UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
            }
        }

        /// <summary>
        /// Fires on every peer (host and clients alike, each getting their own local callback once
        /// FishNet's global scenes finish loading on their machine) for every global scene
        /// load/unload, not just <see cref="StartGame"/>'s.
        ///
        /// Unconditionally unloads whatever <see cref="ContentSceneManager"/> currently has loaded
        /// locally (e.g. the lobby content scene, loaded via LoadBundle from the main menu) - that
        /// manager is a separate, non-networked system that StartGame's global-scene load/unload
        /// knows nothing about, so without this the lobby UI would stay loaded underneath gameplay
        /// forever. Safe to call every time: once ContentSceneManager has nothing loaded, it's a
        /// no-op, so later unrelated global loads (e.g. a future level transition) don't do anything
        /// here.
        ///
        /// The GameMode-spawning half below stays server-only - filters to the one load it queued
        /// via <see cref="_pendingBundle"/> and ignores the rest (e.g. a future return-to-lobby load).
        /// Spawns exactly one <see cref="GameModeBase"/> - the bundle's own
        /// <see cref="ContentBundle.GameModePrefab"/> if it has one, otherwise
        /// <see cref="defaultGameModePrefab"/> - into the newly loaded base scene, so pawn spawning
        /// still happens for bundles that don't need a custom GameMode.
        /// </summary>
        private void HandleLoadEnd(SceneLoadEndEventArgs args)
        {
            ContentSceneManager.UnloadActiveBundle();

            foreach (UnityEngine.SceneManagement.Scene loadedScene in args.LoadedScenes)
                _gameplaySceneNames.Add(loadedScene.name);

            if (!args.QueueData.AsServer || _pendingBundle == null)
                return;

            ContentBundle bundle = _pendingBundle;
            _pendingBundle = null;

            UnityEngine.SceneManagement.Scene gameplayScene = default;
            bool found = false;
            foreach (UnityEngine.SceneManagement.Scene loadedScene in args.LoadedScenes)
            {
                if (loadedScene.name != bundle.BaseScene.SceneName)
                    continue;

                gameplayScene = loadedScene;
                found = true;
                break;
            }

            if (!found)
            {
                Debug.LogError($"{nameof(SessionManager)}: base scene '{bundle.BaseScene.SceneName}' was not among the scenes just loaded - cannot spawn its GameMode.", this);
                return;
            }

            GameModeBase gameModePrefab = bundle.GameModePrefab != null ? bundle.GameModePrefab : defaultGameModePrefab;
            if (gameModePrefab == null)
            {
                Debug.LogError($"{nameof(SessionManager)}: bundle '{bundle.name}' has no GameModePrefab and no {nameof(defaultGameModePrefab)} is assigned - no pawns will spawn.", this);
                return;
            }

            GameModeBase gameMode = Instantiate(gameModePrefab);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(gameMode.gameObject, gameplayScene);
        }
    }
}
