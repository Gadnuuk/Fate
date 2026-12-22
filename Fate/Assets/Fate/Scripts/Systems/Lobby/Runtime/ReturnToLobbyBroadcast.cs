using FishNet.Broadcast;

namespace Fate.Systems.Lobby
{
    /// <summary>
    /// Sent server -> every client (the host's own loopback client included) by
    /// <see cref="SessionManager.ReturnToLobby"/> once the host has unloaded the gameplay scenes.
    /// Each receiver loads the lobby content bundle locally; the connection stays up, so the party
    /// is still together in the lobby and the host can start another game.
    /// </summary>
    public struct ReturnToLobbyBroadcast : IBroadcast
    {
    }
}
