using System;
using System.Collections.Generic;
using Fate.Systems.Lobby;
using FishNet;
using UnityEngine;

namespace Fate.Systems.Settings
{
    public enum GameDifficulty
    {
        Easy,
        Normal,
        Hard,
    }

    /// <summary>
    /// Gameplay settings: difficulty. Difficulty belongs to whoever runs the game - it's locked for
    /// a pure client in a session, and game modes (which run on the server) should read the host's
    /// value through <see cref="Difficulty"/>.
    /// </summary>
    [CreateAssetMenu(fileName = "GameplaySettings", menuName = "Fate/Settings/Gameplay Settings")]
    public class GameplaySettingsCategory : SettingsCategory
    {
        [SerializeField] private GameDifficulty defaultDifficulty = GameDifficulty.Normal;

        private ChoiceSetting _difficulty;

        /// <summary>Raised when the applied difficulty changes.</summary>
        public static event Action<GameDifficulty> DifficultyChanged;

        public GameDifficulty Difficulty { get; private set; } = GameDifficulty.Normal;

        protected override void BuildItems(List<SettingItem> items)
        {
            Difficulty = defaultDifficulty;
            string[] names = Enum.GetNames(typeof(GameDifficulty));

            _difficulty = new ChoiceSetting("difficulty", "Difficulty")
            {
                Description = "How hard the game is. In multiplayer, the host's difficulty is used.",
                InteractableWhen = () => !IsClientOnly,
            };
            _difficulty.SetOptions(names, names, defaultDifficulty.ToString());

            items.Add(_difficulty);
        }

        public override void ApplyAll()
        {
            GameDifficulty selected = Enum.TryParse(_difficulty.SelectedId, out GameDifficulty parsed) ? parsed : defaultDifficulty;
            if (selected == Difficulty)
                return;

            Difficulty = selected;
            DifficultyChanged?.Invoke(selected);
        }

        // Connected to someone else's game - the host decides.
        private static bool IsClientOnly => InstanceFinder.IsClientStarted && !SessionManager.IsHost;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => DifficultyChanged = null;
    }
}
