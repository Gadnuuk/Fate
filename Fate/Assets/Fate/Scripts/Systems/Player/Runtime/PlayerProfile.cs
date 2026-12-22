using System;

namespace Fate.Systems.Player
{
    /// <summary>
    /// A single saved local player profile. Currently just an identity; this will grow into the
    /// container for progress and other per-player save data.
    /// </summary>
    [Serializable]
    public class PlayerProfile
    {
        public PlayerId PlayerId;

        /// <summary>
        /// The pawn this player last picked in the lobby (a <c>PawnCatalog</c> id). Empty means
        /// "no preference" - the GameMode's default pawn is used.
        /// </summary>
        public string PawnId;

        public PlayerProfile()
        {
        }

        public PlayerProfile(PlayerId playerId)
        {
            PlayerId = playerId;
        }
    }
}
